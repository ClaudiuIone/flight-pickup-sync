namespace CrewPickup.Core;

public readonly record struct FlightKey(string FlightNumber, DateOnly FlightDate);

public sealed record TripSeed(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset ScheduledFlightTime,
    DateTimeOffset PickupTime,
    bool ManualOverride);

public sealed record TripLoad(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset ScheduledFlightTime,
    DateTimeOffset PickupTime,
    bool ManualOverride,
    string? Market,
    string? Airport,
    string? Hotel,
    int? CrewCount)
{
    public TripSeed ToSeed() => new(
        TripId,
        FlightNumber,
        FlightDate,
        Direction,
        ScheduledFlightTime,
        PickupTime,
        ManualOverride);
}

public sealed record FlightMessage(
    string UpdateId,
    string FlightNumber,
    DateOnly FlightDate,
    string Status,
    DateTimeOffset? ScheduledDeparture,
    DateTimeOffset? ScheduledArrival,
    DateTimeOffset? EstimatedDeparture,
    DateTimeOffset? EstimatedArrival,
    DateTimeOffset SourceTimestamp);

public sealed record TripState(
    string TripId,
    string Direction,
    DateTimeOffset PickupTime,
    bool ManualOverride,
    bool Cancelled);

public sealed record FlightSnapshot(
    string FlightNumber,
    DateOnly FlightDate,
    DateTimeOffset? Watermark,
    IReadOnlyList<TripState> Trips);

public sealed record TripMutation(string TripId, DateTimeOffset PickupTime, bool Cancelled);

public sealed record HistoryEntry(
    string TripId,
    string UpdateId,
    DateTimeOffset At,
    string Change,
    HistoryValue From,
    HistoryValue To);

public sealed record FlightApplyResult(
    bool Applied,
    DateTimeOffset? Watermark,
    IReadOnlyList<TripMutation> Mutations,
    IReadOnlyList<HistoryEntry> History)
{
    public static FlightApplyResult Ignored(DateTimeOffset watermark) =>
        new(false, watermark, [], []);

    public static FlightApplyResult Accepted(
        DateTimeOffset watermark,
        IReadOnlyList<TripMutation> mutations,
        IReadOnlyList<HistoryEntry> history) =>
        new(true, watermark, mutations, history);
}

public sealed record TripResult(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset ScheduledFlightTime,
    DateTimeOffset BookedPickupTime,
    DateTimeOffset PickupTime,
    bool ManualOverride,
    bool Cancelled,
    IReadOnlyList<HistoryEntry> History);

public sealed record SyncSnapshot(
    IReadOnlyList<TripResult> Trips,
    IReadOnlyDictionary<FlightKey, DateTimeOffset?> Watermarks);

public sealed record StaleTrip(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset PickupTime,
    DateTimeOffset? NewestUpdateAt,
    string Reason);
