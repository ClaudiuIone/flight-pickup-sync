using CrewPickup.Core;

namespace CrewPickup.Tests;

public sealed class SuppliedFileTests
{
    private readonly IReadOnlyList<TripLoad> loads = TripFile.Load(SampleFiles.Trips);
    private readonly IReadOnlyList<FlightMessage> messages = FlightFile.Load(SampleFiles.Updates);

    [Fact]
    public void Loader_keeps_every_trip_field_and_the_rules_do_not_read_the_unused_ones()
    {
        Assert.Equal(50, loads.Count);
        Assert.Equal(212, messages.Count);
        Assert.Equal(190, messages.Select(message => message.UpdateId).Distinct().Count());

        TripLoad first = loads.Single(load => load.TripId == "T1001");
        Assert.Equal("PNS", first.Market);
        Assert.Equal("PNS", first.Airport);
        Assert.Equal("PNS Downtown Suites", first.Hotel);
        Assert.Equal(3, first.CrewCount);
        Assert.Equal(first.ToSeed(), (first with { Market = "OTHER", Airport = "XXX", Hotel = "YYY", CrewCount = 99 }).ToSeed());

        Assert.Equal(Sample.At("2027-01-14T18:20:00Z"), Pickup("T1006"));
        Assert.Equal(Sample.At("2027-01-14T15:45:00Z"), Pickup("T1013"));
        Assert.Equal(Sample.At("2027-01-14T16:35:00Z"), Pickup("T1020"));
        Assert.Equal(Sample.At("2027-01-15T08:40:00Z"), Pickup("T1037"));
        Assert.Equal(Sample.At("2027-01-15T16:45:00Z"), Pickup("T1045"));
        Assert.All(loads.Where(load => load.TripId is "T1006" or "T1013" or "T1020" or "T1037" or "T1045"), load => Assert.True(load.ManualOverride));
    }

    [Fact]
    public void Replay_of_the_supplied_file()
    {
        SyncSnapshot snapshot = FlightRules.Replay(loads.Select(load => load.ToSeed()).ToList(), messages);
        Dictionary<string, ExpectedTrip> expected = ExpectedTrips();
        Assert.Equal(expected.Count, snapshot.Trips.Count);

        foreach (TripResult trip in snapshot.Trips)
        {
            ExpectedTrip row = expected[trip.TripId];
            Assert.Equal(row.Flight, trip.FlightNumber);
            Assert.Equal(DateOnly.Parse(row.Date), trip.FlightDate);
            Assert.Equal(row.Direction, trip.Direction);
            Assert.Equal(row.Manual, trip.ManualOverride);
            Assert.Equal(row.Cancelled, trip.Cancelled);
            Assert.Equal(Sample.At(row.Pickup), trip.PickupTime);
            Assert.Equal(row.History, trip.History.Count);
            Assert.Equal(row.Moved, trip.PickupTime != trip.BookedPickupTime);
        }

        Assert.Equal(39, snapshot.Trips.Count(trip => trip.PickupTime != trip.BookedPickupTime));
        Assert.Equal("T1016", Assert.Single(snapshot.Trips, trip => trip.Cancelled).TripId);
        Assert.Equal(new DateOnly(2027, 1, 15), snapshot.Trips.Single(trip => trip.TripId == "T1049").FlightDate);
        Assert.Equal(Sample.At("2027-01-16T00:35:00Z"), snapshot.Trips.Single(trip => trip.TripId == "T1049").PickupTime);

        TripResult t1001 = snapshot.Trips.Single(trip => trip.TripId == "T1001");
        HistoryEntry t1001Entry = Assert.Single(t1001.History);
        Assert.Equal("U0004", t1001Entry.UpdateId);
        Assert.Equal(messages.Single(message => message.UpdateId == "U0004").SourceTimestamp, t1001Entry.At);
        Sample.AssertClock(t1001Entry.From, "2027-01-14T18:05:00Z");
        Sample.AssertClock(t1001Entry.To, "2027-01-14T18:25:00Z");
        Assert.Equal(
            messages.Single(message => message.UpdateId == "U0004").SourceTimestamp,
            snapshot.Watermarks[new FlightKey("OO3245", new DateOnly(2027, 1, 14))]);

        TripResult t1004 = snapshot.Trips.Single(trip => trip.TripId == "T1004");
        Assert.Equal(["U0014", "U0015"], t1004.History.Select(entry => entry.UpdateId).ToArray());
        Sample.AssertClock(t1004.History[0].From, "2027-01-14T12:15:00Z");
        Sample.AssertClock(t1004.History[0].To, "2027-01-14T12:40:00Z");
        Sample.AssertClock(t1004.History[1].From, "2027-01-14T12:40:00Z");
        Sample.AssertClock(t1004.History[1].To, "2027-01-14T12:30:00Z");

        TripResult t1006 = snapshot.Trips.Single(trip => trip.TripId == "T1006");
        Assert.Equal(["U0024", "U0025"], t1006.History.Select(entry => entry.UpdateId).ToArray());
        Assert.All(t1006.History, entry =>
        {
            Assert.Equal(HistoryChanges.Skipped, entry.Change);
            Assert.Equal(entry.From, entry.To);
        });

        TripResult t1009 = snapshot.Trips.Single(trip => trip.TripId == "T1009");
        Assert.Empty(t1009.History);
        Assert.False(t1009.Cancelled);
        Assert.Equal(Sample.At("2027-01-14T19:00:00Z"), t1009.PickupTime);

        TripResult t1016 = snapshot.Trips.Single(trip => trip.TripId == "T1016");
        HistoryEntry cancelled = Assert.Single(t1016.History);
        Assert.Equal("U0055", cancelled.UpdateId);
        Assert.Equal(HistoryChanges.Cancelled, cancelled.Change);
        Sample.AssertFlag(cancelled.From, false);
        Sample.AssertFlag(cancelled.To, true);
        Assert.Equal(Sample.At("2027-01-14T18:00:00Z"), t1016.PickupTime);

        TripResult t1022 = snapshot.Trips.Single(trip => trip.TripId == "T1022");
        Assert.Empty(t1022.History);
        Assert.Equal(Sample.At("2027-01-14T18:45:00Z"), t1022.PickupTime);

        DateTimeOffset asOf = Sample.At("2027-01-14T20:00:00Z");
        IReadOnlyList<StaleTrip> stale = FlightRules.FindStale(loads.Select(load => load.ToSeed()).ToList(), messages, asOf, StaleWindow.Default);
        IReadOnlyList<ExpectedStale> expectedStale = StaleRows();
        Assert.Equal(expectedStale.Select(row => row.TripId), stale.Select(trip => trip.TripId));
        for (int index = 0; index < stale.Count; index++)
        {
            Assert.Equal(expectedStale[index].Reason, stale[index].Reason);
            Assert.Equal(Sample.At(expectedStale[index].Pickup), stale[index].PickupTime);
            string? newest = expectedStale[index].Newest;
            if (newest is null)
            {
                Assert.Null(stale[index].NewestUpdateAt);
            }
            else
            {
                Assert.Equal(Sample.At(newest), stale[index].NewestUpdateAt);
            }
        }

        Assert.NotEqual(
            snapshot.Trips.Single(trip => trip.TripId == "T1031").PickupTime,
            stale.Single(trip => trip.TripId == "T1031").PickupTime);
        Assert.DoesNotContain(stale, trip => trip.TripId is "T1030" or "T1043" or "T1047" or "T1009" or "T1028" or "T1016");
    }

    [Fact]
    public async Task Accepting_the_file_twice_matches_one_call_to_Replay()
    {
        List<TripSeed> seeds = loads.Select(load => load.ToSeed()).ToList();
        SyncSnapshot replay = FlightRules.Replay(seeds, messages);
        InMemoryCrewPickupStore store = InMemoryCrewPickupStore.FromLoads(loads);
        var service = new FlightUpdateService(store);
        foreach (FlightMessage message in messages)
        {
            await service.AcceptAsync(message, CancellationToken.None);
        }

        foreach (FlightMessage message in messages)
        {
            Assert.Equal(AcceptOutcome.Duplicate, await service.AcceptAsync(message, CancellationToken.None));
        }

        foreach (TripResult expected in replay.Trips)
        {
            TripResult? actual = await store.ReadTripAsync(expected.TripId, CancellationToken.None);
            Assert.NotNull(actual);
            Assert.Equal(expected.PickupTime, actual.PickupTime);
            Assert.Equal(expected.Cancelled, actual.Cancelled);
            Assert.Equal(expected.ManualOverride, actual.ManualOverride);
            Assert.Equal(expected.History.ToArray(), actual.History.ToArray());
        }

        DateTimeOffset asOf = Sample.At("2027-01-14T20:00:00Z");
        (IReadOnlyList<TripSeed> storedTrips, IReadOnlyList<FlightMessage> storedMessages) =
            await store.ReadStaleInputsAsync(CancellationToken.None);
        IReadOnlyList<StaleTrip> fromStore = FlightRules.FindStale(storedTrips, storedMessages, asOf, StaleWindow.Default);
        IReadOnlyList<StaleTrip> fromFile = FlightRules.FindStale(seeds, messages, asOf, StaleWindow.Default);
        Assert.Equal(fromFile.Select(trip => (trip.TripId, trip.PickupTime, trip.NewestUpdateAt, trip.Reason)).ToArray(),
            fromStore.Select(trip => (trip.TripId, trip.PickupTime, trip.NewestUpdateAt, trip.Reason)).ToArray());
        Assert.Equal(190, store.MessageCount);
    }

    private DateTimeOffset Pickup(string tripId) => loads.Single(load => load.TripId == tripId).PickupTime;

    private static Dictionary<string, ExpectedTrip> ExpectedTrips()
    {
        const string text = """
            T1001|OO3245|2027-01-14|A2H|false|false|2027-01-14T18:25:00Z|1|true
            T1002|UA3861|2027-01-14|H2A|false|false|2027-01-14T13:20:00Z|1|true
            T1003|OO2366|2027-01-14|A2H|false|false|2027-01-14T09:30:00Z|1|true
            T1004|WN3630|2027-01-14|H2A|false|false|2027-01-14T12:30:00Z|2|true
            T1005|UA1143|2027-01-14|A2H|false|false|2027-01-14T13:50:00Z|1|true
            T1006|DL1794|2027-01-14|H2A|true|false|2027-01-14T18:20:00Z|2|false
            T1007|5X3679|2027-01-14|A2H|false|false|2027-01-14T08:55:00Z|2|true
            T1008|WN3227|2027-01-14|H2A|false|false|2027-01-14T11:30:00Z|1|true
            T1009|DL1479|2027-01-14|A2H|false|false|2027-01-14T19:00:00Z|0|false
            T1010|DL5060|2027-01-14|H2A|false|false|2027-01-14T08:40:00Z|1|true
            T1011|OO4677|2027-01-14|A2H|false|false|2027-01-14T14:25:00Z|1|true
            T1012|OO5107|2027-01-14|H2A|false|false|2027-01-14T21:30:00Z|3|true
            T1013|UA3134|2027-01-14|A2H|true|false|2027-01-14T15:45:00Z|2|false
            T1014|DL3325|2027-01-14|H2A|false|false|2027-01-14T15:30:00Z|2|true
            T1015|UA4951|2027-01-14|A2H|false|false|2027-01-14T17:45:00Z|1|true
            T1016|DL4916|2027-01-14|H2A|false|true|2027-01-14T18:00:00Z|1|false
            T1017|OO5646|2027-01-14|A2H|false|false|2027-01-14T09:05:00Z|2|true
            T1018|UA654|2027-01-14|H2A|false|false|2027-01-14T17:40:00Z|2|true
            T1019|DL3712|2027-01-14|A2H|false|false|2027-01-14T23:45:00Z|3|true
            T1020|5X2991|2027-01-14|H2A|true|false|2027-01-14T16:35:00Z|2|false
            T1021|DL3611|2027-01-14|A2H|false|false|2027-01-14T22:10:00Z|2|true
            T1022|5X419|2027-01-14|H2A|false|false|2027-01-14T18:45:00Z|0|false
            T1023|DL323|2027-01-14|A2H|false|false|2027-01-15T01:10:00Z|2|true
            T1024|WN5388|2027-01-14|H2A|false|false|2027-01-14T19:00:00Z|2|true
            T1025|OO3817|2027-01-14|A2H|false|false|2027-01-14T14:00:00Z|1|true
            T1026|OO1084|2027-01-14|H2A|false|false|2027-01-14T15:10:00Z|1|true
            T1027|5X3505|2027-01-14|A2H|false|false|2027-01-14T14:05:00Z|1|true
            T1028|DL3178|2027-01-14|H2A|false|false|2027-01-14T03:30:00Z|0|false
            T1029|5X5878|2027-01-14|A2H|false|false|2027-01-14T15:20:00Z|1|true
            T1030|5X4297|2027-01-14|H2A|false|false|2027-01-14T20:20:00Z|3|true
            T1031|OO3245|2027-01-15|A2H|false|false|2027-01-15T19:10:00Z|1|true
            T1032|UA3861|2027-01-15|H2A|false|false|2027-01-15T05:40:00Z|1|true
            T1033|OO2366|2027-01-15|A2H|false|false|2027-01-15T09:30:00Z|1|true
            T1034|WN3630|2027-01-15|H2A|false|false|2027-01-15T09:00:00Z|2|true
            T1035|DL4822|2027-01-15|A2H|false|false|2027-01-15T22:05:00Z|1|true
            T1036|5X1000|2027-01-15|H2A|false|false|2027-01-15T10:10:00Z|2|true
            T1037|5X5531|2027-01-15|A2H|true|false|2027-01-15T08:40:00Z|2|false
            T1038|5X1300|2027-01-15|H2A|false|false|2027-01-15T09:20:00Z|1|true
            T1039|OO3710|2027-01-15|A2H|false|false|2027-01-15T09:00:00Z|2|true
            T1040|DL1387|2027-01-15|H2A|false|false|2027-01-15T17:40:00Z|0|false
            T1041|UA2686|2027-01-15|A2H|false|false|2027-01-15T17:15:00Z|0|false
            T1042|OO3849|2027-01-15|H2A|false|false|2027-01-15T16:50:00Z|4|true
            T1043|UA3146|2027-01-15|A2H|false|false|2027-01-15T14:30:00Z|3|true
            T1044|UA983|2027-01-15|H2A|false|false|2027-01-15T17:50:00Z|2|true
            T1045|WN3188|2027-01-15|A2H|true|false|2027-01-15T16:45:00Z|1|false
            T1046|5X2322|2027-01-15|H2A|false|false|2027-01-15T04:40:00Z|1|true
            T1047|OO3436|2027-01-15|A2H|false|false|2027-01-15T11:45:00Z|1|true
            T1048|UA2305|2027-01-15|H2A|false|false|2027-01-15T18:05:00Z|1|true
            T1049|OO922|2027-01-15|A2H|false|false|2027-01-16T00:35:00Z|2|true
            T1050|UA4920|2027-01-15|H2A|false|false|2027-01-15T10:20:00Z|1|true
            """;
        return text.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ExpectedTrip.Parse)
            .ToDictionary(row => row.TripId);
    }

    private static IReadOnlyList<ExpectedStale> StaleRows()
    {
        const string text = """
            T1012|update_older_than_window|2027-01-14T21:30:00Z|2027-01-14T04:32:00Z
            T1019|update_older_than_window|2027-01-14T23:45:00Z|2027-01-14T09:57:00Z
            T1021|update_older_than_window|2027-01-14T22:10:00Z|2027-01-13T23:28:00Z
            T1023|update_older_than_window|2027-01-15T01:10:00Z|2027-01-14T11:58:00Z
            T1031|no_update|2027-01-15T18:30:00Z|
            T1032|update_older_than_window|2027-01-15T05:40:00Z|2027-01-14T13:46:00Z
            T1033|update_older_than_window|2027-01-15T09:30:00Z|2027-01-14T17:00:00Z
            T1034|no_update|2027-01-15T08:45:00Z|
            T1035|no_update|2027-01-15T21:35:00Z|
            T1036|update_older_than_window|2027-01-15T10:10:00Z|2027-01-14T17:55:00Z
            T1037|no_update|2027-01-15T08:40:00Z|
            T1038|no_update|2027-01-15T08:55:00Z|
            T1039|no_update|2027-01-15T08:30:00Z|
            T1040|no_update|2027-01-15T17:40:00Z|
            T1041|no_update|2027-01-15T17:15:00Z|
            T1042|no_update|2027-01-15T15:40:00Z|
            T1044|no_update|2027-01-15T17:00:00Z|
            T1045|no_update|2027-01-15T16:45:00Z|
            T1046|update_older_than_window|2027-01-15T04:40:00Z|2027-01-14T16:04:00Z
            T1048|update_older_than_window|2027-01-15T18:05:00Z|2027-01-14T08:55:00Z
            T1049|no_update|2027-01-15T23:45:00Z|
            T1050|update_older_than_window|2027-01-15T10:20:00Z|2027-01-14T17:22:00Z|
            """;
        return text.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ExpectedStale.Parse)
            .ToList();
    }

    private sealed record ExpectedTrip(
        string TripId,
        string Flight,
        string Date,
        string Direction,
        bool Manual,
        bool Cancelled,
        string Pickup,
        int History,
        bool Moved)
    {
        public static ExpectedTrip Parse(string line)
        {
            string[] parts = line.Split('|');
            return new ExpectedTrip(
                parts[0],
                parts[1],
                parts[2],
                parts[3] == "A2H" ? Directions.AirportToHotel : Directions.HotelToAirport,
                bool.Parse(parts[4]),
                bool.Parse(parts[5]),
                parts[6],
                int.Parse(parts[7]),
                bool.Parse(parts[8]));
        }
    }

    private sealed record ExpectedStale(string TripId, string Reason, string Pickup, string? Newest)
    {
        public static ExpectedStale Parse(string line)
        {
            string[] parts = line.Split('|');
            return new ExpectedStale(parts[0], parts[1], parts[2], parts[3].Length == 0 ? null : parts[3]);
        }
    }
}
