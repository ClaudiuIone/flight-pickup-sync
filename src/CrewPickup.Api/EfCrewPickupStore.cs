using CrewPickup.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CrewPickup.Api;

public sealed class EfCrewPickupStore(CrewPickupDb db) : ICrewPickupStore
{
    public async Task<T> InTransactionAsync<T>(
        Func<IFlightUpdateSession, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            T result = await work(new Session(db), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new DuplicateUpdateException();
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<TripResult?> ReadTripAsync(string tripId, CancellationToken cancellationToken)
    {
        TripRow? trip = await db.Trips.AsNoTracking().FirstOrDefaultAsync(row => row.TripId == tripId, cancellationToken);
        if (trip is null)
        {
            return null;
        }

        List<TripHistoryRow> historyRows = await db.TripHistory.AsNoTracking()
            .Where(row => row.TripId == tripId)
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return trip.ToResult(historyRows.Select(row => row.ToEntry()).ToList());
    }

    public async Task<(IReadOnlyList<TripSeed> Trips, IReadOnlyList<FlightMessage> Messages)> ReadStaleInputsAsync(
        CancellationToken cancellationToken)
    {
        List<TripRow> tripRows = await db.Trips.AsNoTracking()
            .OrderBy(row => row.TripId)
            .ToListAsync(cancellationToken);
        List<FlightMessageRow> messageRows = await db.FlightMessages.AsNoTracking()
            .OrderBy(row => row.ReceivedOrder)
            .ToListAsync(cancellationToken);
        return (
            tripRows.Select(row => row.ToSeed()).ToList(),
            messageRows.Select(row => row.ToMessage()).ToList());
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        return exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    }

    private sealed class Session(CrewPickupDb db) : IFlightUpdateSession
    {
        private FlightRow? lockedFlight;
        private Dictionary<string, TripRow>? lockedTrips;

        public Task<bool> UpdateExistsAsync(string updateId, CancellationToken cancellationToken) =>
            db.FlightMessages.AnyAsync(row => row.UpdateId == updateId, cancellationToken);

        public Task<bool> AnyTripAsync(string flightNumber, DateOnly flightDate, CancellationToken cancellationToken) =>
            db.Trips.AnyAsync(
                row => row.FlightNumber == flightNumber && row.FlightDate == flightDate,
                cancellationToken);

        public async Task<FlightSnapshot> LockFlightAsync(
            string flightNumber,
            DateOnly flightDate,
            CancellationToken cancellationToken)
        {
            await EnsureFlightRowAsync(flightNumber, flightDate, cancellationToken);

            // Updating the row locks it until this transaction commits. A second
            // message for the same flight waits here, then reads the watermark
            // that the first message saved.
            await db.Flights
                .Where(row => row.FlightNumber == flightNumber && row.FlightDate == flightDate)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.Watermark, row => row.Watermark),
                    cancellationToken);

            lockedFlight = await db.Flights.SingleAsync(
                row => row.FlightNumber == flightNumber && row.FlightDate == flightDate,
                cancellationToken);

            List<TripRow> trips = await db.Trips
                .Where(row => row.FlightNumber == flightNumber && row.FlightDate == flightDate)
                .ToListAsync(cancellationToken);
            lockedTrips = trips.ToDictionary(row => row.TripId, StringComparer.Ordinal);
            return new FlightSnapshot(
                flightNumber,
                flightDate,
                lockedFlight.Watermark,
                trips
                    .OrderBy(row => row.TripId, StringComparer.Ordinal)
                    .Select(row => new TripState(row.TripId, row.Direction, row.PickupTime, row.ManualOverride, row.Cancelled))
                    .ToList());
        }

        public async Task InsertMessageAsync(FlightMessage message, string outcome, CancellationToken cancellationToken)
        {
            db.FlightMessages.Add(FlightMessageRow.FromMessage(message, outcome));
            if (outcome != MessageOutcomes.Applied)
            {
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task SaveAppliedAsync(
            DateTimeOffset watermark,
            IReadOnlyList<TripMutation> mutations,
            IReadOnlyList<HistoryEntry> history,
            CancellationToken cancellationToken)
        {
            if (lockedFlight is null || lockedTrips is null)
            {
                throw new InvalidOperationException("The flight row wasn't locked.");
            }

            lockedFlight.Watermark = watermark;
            foreach (TripMutation mutation in mutations)
            {
                TripRow trip = lockedTrips[mutation.TripId];
                trip.PickupTime = mutation.PickupTime;
                trip.Cancelled = mutation.Cancelled;
            }

            await db.SaveChangesAsync(cancellationToken);

            // Each entry is inserted on its own so the identity values follow the
            // order that the message produced.
            foreach (HistoryEntry entry in history)
            {
                db.TripHistory.Add(new TripHistoryRow
                {
                    TripId = entry.TripId,
                    UpdateId = entry.UpdateId,
                    At = entry.At,
                    Change = entry.Change,
                    FromValue = HistoryValue.Encode(entry.From),
                    ToValue = HistoryValue.Encode(entry.To),
                });
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        private async Task EnsureFlightRowAsync(
            string flightNumber,
            DateOnly flightDate,
            CancellationToken cancellationToken)
        {
            bool exists = await db.Flights.AnyAsync(
                row => row.FlightNumber == flightNumber && row.FlightDate == flightDate,
                cancellationToken);
            if (exists)
            {
                return;
            }

            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction = db.Database.CurrentTransaction
                ?? throw new InvalidOperationException("The flight row is created inside the message transaction.");
            var created = new FlightRow
            {
                FlightNumber = flightNumber,
                FlightDate = flightDate,
            };
            db.Flights.Add(created);
            await transaction.CreateSavepointAsync("ensure_flight", cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                await transaction.RollbackToSavepointAsync("ensure_flight", cancellationToken);
                db.Entry(created).State = EntityState.Detached;
            }
        }
    }
}
