using CrewPickup.Core;

namespace CrewPickup.Tests;

public sealed class RuleTests
{
    [Fact]
    public void Newer_delay_then_older_delay_keeps_only_the_newer_pickup()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T12:00:00Z");
        FlightMessage newer = Sample.Message("U2", FlightStatuses.Delayed, "2027-01-14T10:00:00Z", estimatedDeparture: "2027-01-14T15:00:00Z");
        FlightMessage older = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T09:00:00Z", estimatedDeparture: "2027-01-14T16:00:00Z");

        TripResult trip = Replay(seed, newer, older);

        Assert.Equal(Sample.At("2027-01-14T13:30:00Z"), trip.PickupTime);
        HistoryEntry entry = Assert.Single(trip.History);
        Assert.Equal("U2", entry.UpdateId);
        Assert.Equal(HistoryChanges.PickupTime, entry.Change);
        Sample.AssertClock(entry.From, "2027-01-14T12:00:00Z");
        Sample.AssertClock(entry.To, "2027-01-14T13:30:00Z");
    }

    [Fact]
    public void Message_for_another_flight_date_leaves_the_trip_unchanged()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:05:00Z");
        FlightMessage otherDay = Sample.Message(
            "U1",
            FlightStatuses.Delayed,
            "2027-01-13T04:00:00Z",
            estimatedArrival: "2027-01-13T20:00:00Z",
            date: "2027-01-13");

        TripResult trip = Replay(seed, otherDay);

        Assert.Equal(seed.PickupTime, trip.PickupTime);
        Assert.False(trip.Cancelled);
        Assert.Empty(trip.History);
    }

    [Fact]
    public void Manual_trip_keeps_its_pickup_and_records_one_skip()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T18:20:00Z", manual: true);
        FlightMessage delay = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T16:30:00Z", estimatedDeparture: "2027-01-14T20:00:00Z");

        TripResult trip = Replay(seed, delay);

        Assert.Equal(seed.PickupTime, trip.PickupTime);
        HistoryEntry entry = Assert.Single(trip.History);
        Assert.Equal(HistoryChanges.Skipped, entry.Change);
        Assert.Equal(entry.From, entry.To);
        Sample.AssertClock(entry.From, "2027-01-14T18:20:00Z");
    }

    [Fact]
    public void Cancellation_before_an_older_delay_freezes_the_pickup()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T18:00:00Z");
        FlightMessage cancellation = Sample.Message(
            "U1",
            FlightStatuses.Cancelled,
            "2027-01-14T13:35:00Z",
            estimatedDeparture: null,
            estimatedArrival: null);
        FlightMessage olderDelay = Sample.Message(
            "U2",
            FlightStatuses.Delayed,
            "2027-01-14T12:00:00Z",
            estimatedDeparture: "2027-01-14T20:05:00Z");

        TripResult trip = Replay(seed, cancellation, olderDelay);

        Assert.True(trip.Cancelled);
        Assert.Equal(seed.PickupTime, trip.PickupTime);
        HistoryEntry entry = Assert.Single(trip.History);
        Assert.Equal("U1", entry.UpdateId);
        Assert.Equal(HistoryChanges.Cancelled, entry.Change);
        Sample.AssertFlag(entry.From, false);
        Sample.AssertFlag(entry.To, true);
    }

    [Fact]
    public void Later_delay_after_cancellation_clears_the_flag_and_moves_the_pickup()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:05:00Z");
        FlightMessage cancellation = Sample.Message(
            "U1",
            FlightStatuses.Cancelled,
            "2027-01-14T10:00:00Z",
            estimatedDeparture: null,
            estimatedArrival: null);
        FlightMessage later = Sample.Message(
            "U2",
            FlightStatuses.Delayed,
            "2027-01-14T11:00:00Z",
            estimatedArrival: "2027-01-14T19:00:00Z");

        TripResult trip = Replay(seed, cancellation, later);

        Assert.False(trip.Cancelled);
        Assert.Equal(Sample.At("2027-01-14T19:15:00Z"), trip.PickupTime);
        Assert.Equal(3, trip.History.Count);
        Assert.Equal(HistoryChanges.Cancelled, trip.History[0].Change);
        Sample.AssertFlag(trip.History[0].From, false);
        Sample.AssertFlag(trip.History[0].To, true);
        Assert.Equal("U1", trip.History[0].UpdateId);
        Assert.Equal(HistoryChanges.Cancelled, trip.History[1].Change);
        Assert.Equal("U2", trip.History[1].UpdateId);
        Sample.AssertFlag(trip.History[1].From, true);
        Sample.AssertFlag(trip.History[1].To, false);
        Assert.Equal(HistoryChanges.PickupTime, trip.History[2].Change);
        Assert.Equal("U2", trip.History[2].UpdateId);
        Sample.AssertClock(trip.History[2].To, "2027-01-14T19:15:00Z");
    }

    [Fact]
    public void Manual_trip_can_be_cancelled_without_a_skip_entry()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T18:20:00Z", manual: true);
        FlightMessage cancellation = Sample.Message(
            "U1",
            FlightStatuses.Cancelled,
            "2027-01-14T12:00:00Z",
            estimatedDeparture: null,
            estimatedArrival: null);

        TripResult trip = Replay(seed, cancellation);

        Assert.True(trip.Cancelled);
        Assert.Equal(seed.PickupTime, trip.PickupTime);
        HistoryEntry entry = Assert.Single(trip.History);
        Assert.Equal(HistoryChanges.Cancelled, entry.Change);
    }

    [Fact]
    public void Second_cancellation_adds_no_history()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:05:00Z");
        FlightMessage first = Sample.Message("U1", FlightStatuses.Cancelled, "2027-01-14T10:00:00Z", estimatedDeparture: null, estimatedArrival: null);
        FlightMessage second = Sample.Message("U2", FlightStatuses.Cancelled, "2027-01-14T11:00:00Z", estimatedDeparture: null, estimatedArrival: null);

        TripResult trip = Replay(seed, first, second);

        Assert.True(trip.Cancelled);
        Assert.Single(trip.History);
    }

    [Fact]
    public void Equal_source_times_with_different_ids_are_both_applied()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:05:00Z");
        FlightMessage first = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T10:00:00Z", estimatedArrival: "2027-01-14T18:00:00Z");
        FlightMessage second = Sample.Message("U2", FlightStatuses.Delayed, "2027-01-14T10:00:00Z", estimatedArrival: "2027-01-14T19:00:00Z");

        TripResult trip = Replay(seed, first, second);

        Assert.Equal(Sample.At("2027-01-14T19:15:00Z"), trip.PickupTime);
        Assert.Equal(["U1", "U2"], trip.History.Select(entry => entry.UpdateId).ToArray());
    }

    [Fact]
    public void Clearing_a_cancellation_when_the_pickup_is_unchanged_writes_only_the_flag()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:15:00Z");
        FlightMessage cancellation = Sample.Message(
            "U1",
            FlightStatuses.Cancelled,
            "2027-01-14T10:00:00Z",
            estimatedDeparture: null,
            estimatedArrival: null);
        FlightMessage same = Sample.Message(
            "U2",
            FlightStatuses.Scheduled,
            "2027-01-14T11:00:00Z",
            estimatedArrival: "2027-01-14T18:00:00Z");

        TripResult trip = Replay(seed, cancellation, same);

        Assert.False(trip.Cancelled);
        Assert.Equal(seed.PickupTime, trip.PickupTime);
        Assert.Equal(2, trip.History.Count);
        Assert.Equal([HistoryChanges.Cancelled, HistoryChanges.Cancelled], trip.History.Select(entry => entry.Change).ToArray());
        Sample.AssertFlag(trip.History[1].From, true);
        Sample.AssertFlag(trip.History[1].To, false);
    }

    [Fact]
    public void Same_pickup_writes_no_history_but_blocks_older_news()
    {
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T18:15:00Z");
        FlightMessage same = Sample.Message("U1", FlightStatuses.Scheduled, "2027-01-14T10:00:00Z", estimatedArrival: "2027-01-14T18:00:00Z");
        FlightMessage older = Sample.Message("U2", FlightStatuses.Delayed, "2027-01-14T09:00:00Z", estimatedArrival: "2027-01-14T20:00:00Z");

        TripResult trip = Replay(seed, same, older);

        Assert.Equal(seed.PickupTime, trip.PickupTime);
        Assert.Empty(trip.History);
    }

    [Fact]
    public void Scheduled_and_delayed_use_the_same_formula()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T12:00:00Z");
        TripResult scheduled = Replay(seed, Sample.Message("U1", FlightStatuses.Scheduled, "2027-01-14T08:00:00Z", estimatedDeparture: "2027-01-14T15:00:00Z"));
        TripResult delayed = Replay(seed, Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T08:00:00Z", estimatedDeparture: "2027-01-14T15:00:00Z"));

        Assert.Equal(scheduled.PickupTime, delayed.PickupTime);
        Assert.Equal(Sample.At("2027-01-14T13:30:00Z"), scheduled.PickupTime);
    }

    [Fact]
    public void One_message_updates_every_trip_on_that_flight()
    {
        TripSeed first = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T10:00:00Z");
        TripSeed second = Sample.Trip("T2", Directions.AirportToHotel, "2027-01-14T10:30:00Z");
        FlightMessage message = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T08:00:00Z", estimatedArrival: "2027-01-14T12:00:00Z");
        SyncSnapshot snapshot = FlightRules.Replay([first, second], [message]);

        Assert.All(snapshot.Trips, trip => Assert.Equal(Sample.At("2027-01-14T12:15:00Z"), trip.PickupTime));
        Assert.All(snapshot.Trips, trip => Assert.Single(trip.History));
    }

    [Fact]
    public void Duplicate_update_id_does_not_add_a_second_history_entry()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T12:00:00Z");
        FlightMessage message = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T10:00:00Z", estimatedDeparture: "2027-01-14T15:00:00Z");
        FlightMessage differentBody = message with { EstimatedDeparture = Sample.At("2027-01-14T18:00:00Z") };

        TripResult trip = Replay(seed, message, differentBody);

        Assert.Equal(Sample.At("2027-01-14T13:30:00Z"), trip.PickupTime);
        Assert.Single(trip.History);
    }

    [Fact]
    public void Stale_list_uses_source_time_and_the_booked_pickup()
    {
        DateTimeOffset asOf = Sample.At("2027-01-14T20:00:00Z");
        TripSeed upcoming = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-14T21:00:00Z");
        TripSeed dueNow = Sample.Trip("T2", Directions.AirportToHotel, "2027-01-14T20:00:00Z");
        TripSeed past = Sample.Trip("T3", Directions.AirportToHotel, "2027-01-14T19:00:00Z");
        TripSeed manual = Sample.Trip("T4", Directions.AirportToHotel, "2027-01-15T08:00:00Z", manual: true, flight: "UA200");
        TripSeed fresh = Sample.Trip("T5", Directions.AirportToHotel, "2027-01-14T21:00:00Z", manual: true, flight: "UA300");
        FlightMessage exactlyWindow = Sample.Message("U1", FlightStatuses.Scheduled, "2027-01-14T18:00:00Z", estimatedArrival: "2027-01-14T18:00:00Z", flight: "UA300");
        FlightMessage justOlder = Sample.Message("U2", FlightStatuses.Scheduled, "2027-01-14T17:59:59Z", estimatedArrival: "2027-01-14T18:00:00Z", flight: "UA400");
        TripSeed oldTrip = Sample.Trip("T6", Directions.AirportToHotel, "2027-01-14T21:00:00Z", manual: true, flight: "UA400");

        IReadOnlyList<StaleTrip> none = FlightRules.FindStale([upcoming, dueNow, past, manual], [], asOf, StaleWindow.Default);
        Assert.Equal(["T1", "T4"], none.Select(trip => trip.TripId).ToArray());
        Assert.Equal(StaleReasons.NoUpdate, none[0].Reason);
        Assert.Null(none[0].NewestUpdateAt);

        IReadOnlyList<StaleTrip> exact = FlightRules.FindStale([fresh], [exactlyWindow], asOf, StaleWindow.Default);
        Assert.Empty(exact);

        IReadOnlyList<StaleTrip> older = FlightRules.FindStale([oldTrip], [justOlder], asOf, StaleWindow.Default);
        StaleTrip stale = Assert.Single(older);
        Assert.Equal(StaleReasons.OlderThanWindow, stale.Reason);
        Assert.Equal(justOlder.SourceTimestamp, stale.NewestUpdateAt);

        FlightMessage threeHours = Sample.Message("U3", FlightStatuses.Scheduled, "2027-01-14T17:00:00Z", estimatedArrival: "2027-01-14T21:00:00Z", flight: "UA500");
        TripSeed threeHourTrip = Sample.Trip("T7", Directions.AirportToHotel, "2027-01-14T21:00:00Z", flight: "UA500");
        Assert.Empty(FlightRules.FindStale([threeHourTrip], [threeHours], asOf, TimeSpan.FromHours(6)));
        Assert.Single(FlightRules.FindStale([threeHourTrip], [threeHours], asOf, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void Stale_check_ignores_a_duplicate_whose_first_copy_is_after_asOf()
    {
        DateTimeOffset asOf = Sample.At("2027-01-14T20:00:00Z");
        TripSeed seed = Sample.Trip("T1", Directions.AirportToHotel, "2027-01-15T08:00:00Z");
        FlightMessage first = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T21:00:00Z", estimatedArrival: "2027-01-15T09:00:00Z");
        FlightMessage duplicate = first with
        {
            SourceTimestamp = Sample.At("2027-01-14T12:00:00Z"),
            EstimatedArrival = Sample.At("2027-01-15T10:00:00Z"),
        };

        IReadOnlyList<StaleTrip> stale = FlightRules.FindStale([seed], [first, duplicate], asOf, StaleWindow.Default);

        StaleTrip row = Assert.Single(stale);
        Assert.Equal(StaleReasons.NoUpdate, row.Reason);
        Assert.Equal(seed.PickupTime, row.PickupTime);
    }

    [Fact]
    public void Delays_posted_before_the_on_time_message_move_the_pickup_and_then_return()
    {
        IReadOnlyList<TripLoad> loads = TripFile.Load(SampleFiles.Trips);
        IReadOnlyList<FlightMessage> messages = FlightFile.Load(SampleFiles.Updates);
        TripSeed seed = loads.Single(load => load.TripId == "T1022").ToSeed();
        List<FlightMessage> flightMessages = messages
            .Where(message => message.FlightNumber == seed.FlightNumber && message.FlightDate == seed.FlightDate)
            .ToList();
        FlightMessage onTime = flightMessages.Single(message => message.UpdateId == "U0076");
        List<FlightMessage> delaysFirst = flightMessages.Where(message => message.UpdateId != "U0076").Append(onTime).ToList();

        TripResult trip = FlightRules.Replay([seed], delaysFirst).Trips.Single();

        Assert.Equal(seed.PickupTime, trip.PickupTime);
        Assert.Contains(trip.History, entry => entry.Change == HistoryChanges.PickupTime && entry.To is HistoryValue.Clock clock && clock.Value != seed.PickupTime);
        HistoryEntry lastPickup = trip.History.Last(entry => entry.Change == HistoryChanges.PickupTime);
        Sample.AssertClock(lastPickup.To, "2027-01-14T18:45:00Z");
    }

    [Fact]
    public async Task Service_keeps_one_history_entry_when_the_same_message_arrives_twice()
    {
        TripSeed seed = Sample.Trip("T1", Directions.HotelToAirport, "2027-01-14T12:00:00Z");
        var load = new TripLoad(
            seed.TripId,
            seed.FlightNumber,
            seed.FlightDate,
            seed.Direction,
            seed.ScheduledFlightTime,
            seed.PickupTime,
            seed.ManualOverride,
            "MKT",
            "AIR",
            "Hotel",
            4);
        InMemoryCrewPickupStore store = InMemoryCrewPickupStore.FromLoads([load]);
        var service = new FlightUpdateService(store);
        FlightMessage message = Sample.Message("U1", FlightStatuses.Delayed, "2027-01-14T10:00:00Z", estimatedDeparture: "2027-01-14T15:00:00Z");
        FlightMessage otherBody = message with { EstimatedDeparture = Sample.At("2027-01-14T18:00:00Z") };

        Assert.Equal(AcceptOutcome.Applied, await service.AcceptAsync(message, CancellationToken.None));
        Assert.Equal(AcceptOutcome.Duplicate, await service.AcceptAsync(otherBody, CancellationToken.None));

        TripResult? trip = await store.ReadTripAsync("T1", CancellationToken.None);
        Assert.NotNull(trip);
        Assert.Equal(Sample.At("2027-01-14T13:30:00Z"), trip.PickupTime);
        Assert.Single(trip.History);
        Assert.Equal(1, store.MessageCount);
    }

    [Fact]
    public void Malformed_messages_are_rejected_before_they_can_be_stored()
    {
        Assert.False(MessageValidator.TryParse(Json("{\"updateId\":\"U1\"}"), out _));
        Assert.False(MessageValidator.TryParse(Json(ValidBody(status: "LANDED")), out _));
        Assert.False(MessageValidator.TryParse(Json(ValidBody(estimatedDeparture: "null")), out _));
        Assert.False(MessageValidator.TryParse(Json(ValidBody(source: "2027-01-14T10:00:00")), out _));
        Assert.False(MessageValidator.TryParse(Json(ValidBody(source: "2027-01-14T12:00:00+02:00")), out _));
        Assert.True(MessageValidator.TryParse(Json(ValidBody()), out FlightMessage message));
        Assert.Equal("U1", message.UpdateId);
        Assert.True(MessageValidator.TryParse(Json(ValidBody(status: "CANCELLED", estimatedDeparture: "null", estimatedArrival: "null")), out _));
    }

    [Theory]
    [InlineData("2027-01-14T20:00:00Z", true)]
    [InlineData("2027-01-14T20:00:00+00:00", true)]
    [InlineData("2027-01-14T20:00:00", false)]
    [InlineData("2027-01-14T22:00:00+02:00", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Utc_instants_require_a_zero_offset(string? text, bool expected)
    {
        Assert.Equal(expected, InstantFormat.TryParseUtc(text, out _));
    }

    private static TripResult Replay(TripSeed seed, params FlightMessage[] messages) =>
        FlightRules.Replay([seed], messages).Trips.Single();

    private static System.Text.Json.JsonElement Json(string body)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static string ValidBody(
        string status = "DELAYED",
        string source = "2027-01-14T10:00:00Z",
        string estimatedDeparture = "\"2027-01-14T15:00:00Z\"",
        string estimatedArrival = "\"2027-01-14T16:00:00Z\"") =>
        $$"""
        {
          "updateId": "U1",
          "flightNumber": "UA100",
          "flightDate": "2027-01-14",
          "status": "{{status}}",
          "scheduledDeparture": "2027-01-14T13:00:00Z",
          "scheduledArrival": "2027-01-14T14:00:00Z",
          "estimatedDeparture": {{estimatedDeparture}},
          "estimatedArrival": {{estimatedArrival}},
          "sourceTimestamp": "{{source}}"
        }
        """;
}

internal static class Sample
{
    public static DateTimeOffset At(string text) => InstantFormat.ParseUtc(text);

    public static TripSeed Trip(
        string id,
        string direction,
        string pickup,
        bool manual = false,
        string flight = "UA100",
        string date = "2027-01-14") =>
        new(id, flight, DateOnly.Parse(date), direction, At(pickup), At(pickup), manual);

    public static FlightMessage Message(
        string id,
        string status,
        string source,
        string? departure = "2027-01-14T12:00:00Z",
        string? arrival = "2027-01-14T14:00:00Z",
        string? estimatedDeparture = "2027-01-14T12:00:00Z",
        string? estimatedArrival = "2027-01-14T14:00:00Z",
        string flight = "UA100",
        string date = "2027-01-14") =>
        new(
            id,
            flight,
            DateOnly.Parse(date),
            status,
            departure is null ? null : At(departure),
            arrival is null ? null : At(arrival),
            estimatedDeparture is null ? null : At(estimatedDeparture),
            estimatedArrival is null ? null : At(estimatedArrival),
            At(source));

    public static void AssertClock(HistoryValue value, string text)
    {
        HistoryValue.Clock clock = Assert.IsType<HistoryValue.Clock>(value);
        Assert.Equal(At(text), clock.Value);
    }

    public static void AssertFlag(HistoryValue value, bool flag)
    {
        HistoryValue.Flag parsed = Assert.IsType<HistoryValue.Flag>(value);
        Assert.Equal(flag, parsed.Value);
    }
}
