namespace CrewPickup.Core;

public interface IFlightUpdateSession
{
    Task<bool> UpdateExistsAsync(string updateId, CancellationToken cancellationToken);

    Task<bool> AnyTripAsync(string flightNumber, DateOnly flightDate, CancellationToken cancellationToken);

    Task<FlightSnapshot> LockFlightAsync(string flightNumber, DateOnly flightDate, CancellationToken cancellationToken);

    Task InsertMessageAsync(FlightMessage message, string outcome, CancellationToken cancellationToken);

    Task SaveAppliedAsync(
        DateTimeOffset watermark,
        IReadOnlyList<TripMutation> mutations,
        IReadOnlyList<HistoryEntry> history,
        CancellationToken cancellationToken);
}

public interface ICrewPickupStore
{
    Task<T> InTransactionAsync<T>(
        Func<IFlightUpdateSession, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken);

    Task<TripResult?> ReadTripAsync(string tripId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<TripSeed> Trips, IReadOnlyList<FlightMessage> Messages)> ReadStaleInputsAsync(
        CancellationToken cancellationToken);
}

public sealed class DuplicateUpdateException : Exception;

public sealed class FlightUpdateService(ICrewPickupStore store)
{
    public async Task<AcceptOutcome> AcceptAsync(FlightMessage message, CancellationToken cancellationToken)
    {
        try
        {
            return await store.InTransactionAsync(async (session, token) =>
            {
                if (await session.UpdateExistsAsync(message.UpdateId, token))
                {
                    return AcceptOutcome.Duplicate;
                }

                if (!await session.AnyTripAsync(message.FlightNumber, message.FlightDate, token))
                {
                    await session.InsertMessageAsync(message, MessageOutcomes.NoMatchingTrip, token);
                    return AcceptOutcome.NoMatchingTrip;
                }

                FlightSnapshot snapshot = await session.LockFlightAsync(message.FlightNumber, message.FlightDate, token);
                FlightApplyResult result = FlightRules.Apply(snapshot, message);
                string outcome = result.Applied ? MessageOutcomes.Applied : MessageOutcomes.IgnoredOlder;
                await session.InsertMessageAsync(message, outcome, token);
                if (result.Applied)
                {
                    await session.SaveAppliedAsync(
                        result.Watermark!.Value,
                        result.Mutations,
                        result.History,
                        token);
                    return AcceptOutcome.Applied;
                }

                return AcceptOutcome.IgnoredOlder;
            }, cancellationToken);
        }
        catch (DuplicateUpdateException)
        {
            return AcceptOutcome.Duplicate;
        }
    }
}
