namespace CrewPickup.Core;

public static class Directions
{
    public const string AirportToHotel = "AIRPORT_TO_HOTEL";
    public const string HotelToAirport = "HOTEL_TO_AIRPORT";
}

public static class FlightStatuses
{
    public const string Scheduled = "SCHEDULED";
    public const string Delayed = "DELAYED";
    public const string Cancelled = "CANCELLED";

    public static bool IsKnown(string status) =>
        status is Scheduled or Delayed or Cancelled;

    public static bool UsesFormula(string status) =>
        status is Scheduled or Delayed;
}

public static class HistoryChanges
{
    public const string PickupTime = "pickupTime";
    public const string Cancelled = "cancelled";
    public const string Skipped = "skipped";
}

public static class MessageOutcomes
{
    public const string Applied = "applied";
    public const string IgnoredOlder = "ignored_older";
    public const string NoMatchingTrip = "no_matching_trip";
}

public static class StaleReasons
{
    public const string NoUpdate = "no_update";
    public const string OlderThanSixHours = "update_older_than_6_hours";
}

public enum AcceptOutcome
{
    Applied,
    IgnoredOlder,
    NoMatchingTrip,
    Duplicate,
}
