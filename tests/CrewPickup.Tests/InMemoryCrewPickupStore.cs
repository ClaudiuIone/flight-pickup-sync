using CrewPickup.Core;

namespace CrewPickup.Tests;

internal sealed class InMemoryCrewPickupStore : ICrewPickupStore
{
    private readonly Dictionary<string, MutableTrip> trips;
    private readonly Dictionary<FlightKey, DateTimeOffset?> watermarks = [];
    private readonly Dictionary<string, FlightMessage> messages = new(StringComparer.Ordinal);
    private readonly List<FlightMessage> messageOrder = [];

    private InMemoryCrewPickupStore(Dictionary<string, MutableTrip> trips)
    {
        this.trips = trips;
    }

    public int MessageCount => messages.Count;

    public static InMemoryCrewPickupStore FromLoads(IReadOnlyList<TripLoad> loads)
    {
        Dictionary<string, MutableTrip> trips = loads.ToDictionary(
            load => load.TripId,
            load => new MutableTrip(load),
            StringComparer.Ordinal);
        return new InMemoryCrewPickupStore(trips);
    }

    public Task<T> InTransactionAsync<T>(
        Func<IFlightUpdateSession, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        work(new Session(this), cancellationToken);

    public Task<TripResult?> ReadTripAsync(string tripId, CancellationToken cancellationToken)
    {
        if (!trips.TryGetValue(tripId, out MutableTrip? trip))
        {
            return Task.FromResult<TripResult?>(null);
        }

        return Task.FromResult<TripResult?>(trip.ToResult());
    }

    public Task<(IReadOnlyList<TripSeed> Trips, IReadOnlyList<FlightMessage> Messages)> ReadStaleInputsAsync(
        CancellationToken cancellationToken)
    {
        List<TripSeed> seeds = trips.Values
            .OrderBy(trip => trip.Load.TripId, StringComparer.Ordinal)
            .Select(trip => trip.Load.ToSeed())
            .ToList();
        return Task.FromResult<(IReadOnlyList<TripSeed>, IReadOnlyList<FlightMessage>)>((seeds, messageOrder.ToArray()));
    }

    private sealed class MutableTrip(TripLoad load)
    {
        public TripLoad Load { get; } = load;

        public DateTimeOffset PickupTime { get; set; } = load.PickupTime;

        public bool Cancelled { get; set; }

        public List<HistoryEntry> History { get; } = [];

        public TripResult ToResult() => new(
            Load.TripId,
            Load.FlightNumber,
            Load.FlightDate,
            Load.Direction,
            Load.ScheduledFlightTime,
            Load.PickupTime,
            PickupTime,
            Load.ManualOverride,
            Cancelled,
            History.ToArray());
    }

    private sealed class Session(InMemoryCrewPickupStore store) : IFlightUpdateSession
    {
        private FlightKey lockedKey;

        public Task<bool> UpdateExistsAsync(string updateId, CancellationToken cancellationToken) =>
            Task.FromResult(store.messages.ContainsKey(updateId));

        public Task<bool> AnyTripAsync(string flightNumber, DateOnly flightDate, CancellationToken cancellationToken) =>
            Task.FromResult(store.trips.Values.Any(trip =>
                trip.Load.FlightNumber == flightNumber && trip.Load.FlightDate == flightDate));

        public Task<FlightSnapshot> LockFlightAsync(
            string flightNumber,
            DateOnly flightDate,
            CancellationToken cancellationToken)
        {
            lockedKey = new FlightKey(flightNumber, flightDate);
            if (!store.watermarks.ContainsKey(lockedKey))
            {
                store.watermarks[lockedKey] = null;
            }

            List<TripState> matches = store.trips.Values
                .Where(trip => trip.Load.FlightNumber == flightNumber && trip.Load.FlightDate == flightDate)
                .OrderBy(trip => trip.Load.TripId, StringComparer.Ordinal)
                .Select(trip => new TripState(
                    trip.Load.TripId,
                    trip.Load.Direction,
                    trip.PickupTime,
                    trip.Load.ManualOverride,
                    trip.Cancelled))
                .ToList();
            return Task.FromResult(new FlightSnapshot(flightNumber, flightDate, store.watermarks[lockedKey], matches));
        }

        public Task InsertMessageAsync(FlightMessage message, string outcome, CancellationToken cancellationToken)
        {
            if (!store.messages.TryAdd(message.UpdateId, message))
            {
                throw new DuplicateUpdateException();
            }

            store.messageOrder.Add(message);
            return Task.CompletedTask;
        }

        public Task SaveAppliedAsync(
            DateTimeOffset watermark,
            IReadOnlyList<TripMutation> mutations,
            IReadOnlyList<HistoryEntry> history,
            CancellationToken cancellationToken)
        {
            store.watermarks[lockedKey] = watermark;
            foreach (TripMutation mutation in mutations)
            {
                MutableTrip trip = store.trips[mutation.TripId];
                trip.PickupTime = mutation.PickupTime;
                trip.Cancelled = mutation.Cancelled;
            }

            foreach (HistoryEntry entry in history)
            {
                store.trips[entry.TripId].History.Add(entry);
            }

            return Task.CompletedTask;
        }
    }
}
