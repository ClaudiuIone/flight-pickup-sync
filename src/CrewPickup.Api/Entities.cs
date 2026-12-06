using CrewPickup.Core;

namespace CrewPickup.Api;

public sealed class TripRow
{
    public string TripId { get; set; } = "";

    public string FlightNumber { get; set; } = "";

    public DateOnly FlightDate { get; set; }

    public string Direction { get; set; } = "";

    public DateTimeOffset ScheduledFlightTime { get; set; }

    public DateTimeOffset BookedPickupTime { get; set; }

    public DateTimeOffset PickupTime { get; set; }

    public bool ManualOverride { get; set; }

    public bool Cancelled { get; set; }

    public string? Market { get; set; }

    public string? Airport { get; set; }

    public string? Hotel { get; set; }

    public int? CrewCount { get; set; }

    public static TripRow FromLoad(TripLoad load) => new()
    {
        TripId = load.TripId,
        FlightNumber = load.FlightNumber,
        FlightDate = load.FlightDate,
        Direction = load.Direction,
        ScheduledFlightTime = load.ScheduledFlightTime,
        BookedPickupTime = load.PickupTime,
        PickupTime = load.PickupTime,
        ManualOverride = load.ManualOverride,
        Cancelled = false,
        Market = load.Market,
        Airport = load.Airport,
        Hotel = load.Hotel,
        CrewCount = load.CrewCount,
    };

    public TripSeed ToSeed() => new(
        TripId,
        FlightNumber,
        FlightDate,
        Direction,
        ScheduledFlightTime,
        BookedPickupTime,
        ManualOverride);

    public TripResult ToResult(IReadOnlyList<HistoryEntry> history) => new(
        TripId,
        FlightNumber,
        FlightDate,
        Direction,
        ScheduledFlightTime,
        BookedPickupTime,
        PickupTime,
        ManualOverride,
        Cancelled,
        history);
}

public sealed class FlightRow
{
    public string FlightNumber { get; set; } = "";

    public DateOnly FlightDate { get; set; }

    public DateTimeOffset? Watermark { get; set; }
}

public sealed class FlightMessageRow
{
    public string UpdateId { get; set; } = "";

    public string FlightNumber { get; set; } = "";

    public DateOnly FlightDate { get; set; }

    public string Status { get; set; } = "";

    public DateTimeOffset? ScheduledDeparture { get; set; }

    public DateTimeOffset? ScheduledArrival { get; set; }

    public DateTimeOffset? EstimatedDeparture { get; set; }

    public DateTimeOffset? EstimatedArrival { get; set; }

    public DateTimeOffset SourceTimestamp { get; set; }

    public long ReceivedOrder { get; set; }

    public string Outcome { get; set; } = "";

    public static FlightMessageRow FromMessage(FlightMessage message, string outcome) => new()
    {
        UpdateId = message.UpdateId,
        FlightNumber = message.FlightNumber,
        FlightDate = message.FlightDate,
        Status = message.Status,
        ScheduledDeparture = message.ScheduledDeparture,
        ScheduledArrival = message.ScheduledArrival,
        EstimatedDeparture = message.EstimatedDeparture,
        EstimatedArrival = message.EstimatedArrival,
        SourceTimestamp = message.SourceTimestamp,
        Outcome = outcome,
    };

    public FlightMessage ToMessage() => new(
        UpdateId,
        FlightNumber,
        FlightDate,
        Status,
        ScheduledDeparture,
        ScheduledArrival,
        EstimatedDeparture,
        EstimatedArrival,
        SourceTimestamp);
}

public sealed class TripHistoryRow
{
    public long Id { get; set; }

    public string TripId { get; set; } = "";

    public string UpdateId { get; set; } = "";

    public DateTimeOffset At { get; set; }

    public string Change { get; set; } = "";

    public string FromValue { get; set; } = "";

    public string ToValue { get; set; } = "";

    public HistoryEntry ToEntry() => new(
        TripId,
        UpdateId,
        At,
        Change,
        HistoryValue.Decode(Change, FromValue),
        HistoryValue.Decode(Change, ToValue));
}
