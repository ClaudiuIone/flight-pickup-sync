namespace CrewPickup.Core;

public static class FlightRules
{
    private static readonly TimeSpan StaleAge = TimeSpan.FromHours(6);

    public static FlightApplyResult Apply(FlightSnapshot flight, FlightMessage message)
    {
        if (flight.Watermark is DateTimeOffset watermark && message.SourceTimestamp < watermark)
        {
            return FlightApplyResult.Ignored(watermark);
        }

        var history = new List<HistoryEntry>();
        var mutations = new List<TripMutation>();

        foreach (TripState trip in flight.Trips)
        {
            if (message.Status == FlightStatuses.Cancelled)
            {
                ApplyCancellation(trip, message, history, mutations);
                continue;
            }

            if (!FlightStatuses.UsesFormula(message.Status))
            {
                throw new InvalidOperationException($"Status {message.Status} isn't accepted.");
            }

            ApplyEstimate(trip, message, history, mutations);
        }

        return FlightApplyResult.Accepted(message.SourceTimestamp, mutations, history);
    }

    public static SyncSnapshot Replay(
        IReadOnlyList<TripSeed> trips,
        IReadOnlyList<FlightMessage> messagesInArrivalOrder)
    {
        Dictionary<string, WorkingTrip> working = trips.ToDictionary(
            trip => trip.TripId,
            trip => new WorkingTrip(trip),
            StringComparer.Ordinal);
        Dictionary<FlightKey, List<WorkingTrip>> byFlight = working.Values
            .GroupBy(trip => new FlightKey(trip.Seed.FlightNumber, trip.Seed.FlightDate))
            .ToDictionary(group => group.Key, group => group.ToList());
        var watermarks = new Dictionary<FlightKey, DateTimeOffset?>();

        foreach (FlightMessage message in FirstDeliveries(messagesInArrivalOrder))
        {
            var key = new FlightKey(message.FlightNumber, message.FlightDate);
            if (!byFlight.TryGetValue(key, out List<WorkingTrip>? matches))
            {
                continue;
            }

            watermarks.TryGetValue(key, out DateTimeOffset? watermark);
            var snapshot = new FlightSnapshot(
                message.FlightNumber,
                message.FlightDate,
                watermark,
                matches.Select(trip => trip.ToState()).ToList());
            FlightApplyResult result = Apply(snapshot, message);
            if (!result.Applied || result.Watermark is not DateTimeOffset appliedWatermark)
            {
                continue;
            }

            watermarks[key] = appliedWatermark;
            foreach (TripMutation mutation in result.Mutations)
            {
                WorkingTrip trip = working[mutation.TripId];
                trip.PickupTime = mutation.PickupTime;
                trip.Cancelled = mutation.Cancelled;
            }

            foreach (HistoryEntry entry in result.History)
            {
                working[entry.TripId].History.Add(entry);
            }
        }

        List<TripResult> results = working.Values
            .OrderBy(trip => trip.Seed.TripId, StringComparer.Ordinal)
            .Select(trip => trip.ToResult())
            .ToList();
        return new SyncSnapshot(results, watermarks);
    }

    public static IReadOnlyList<StaleTrip> FindStale(
        IReadOnlyList<TripSeed> trips,
        IReadOnlyList<FlightMessage> messagesInArrivalOrder,
        DateTimeOffset asOf)
    {
        // Later messages stay in the log. This check rebuilds the pickup from the
        // booked time and from messages that have a source time at or before asOf.
        List<FlightMessage> stored = FirstDeliveries(messagesInArrivalOrder);
        var received = new List<FlightMessage>(stored.Count);
        foreach (FlightMessage message in stored)
        {
            if (message.SourceTimestamp <= asOf)
            {
                received.Add(message);
            }
        }

        SyncSnapshot replay = Replay(trips, received);
        var newest = new Dictionary<FlightKey, DateTimeOffset>();
        foreach (FlightMessage message in received)
        {
            var key = new FlightKey(message.FlightNumber, message.FlightDate);
            if (!newest.TryGetValue(key, out DateTimeOffset current) || message.SourceTimestamp > current)
            {
                newest[key] = message.SourceTimestamp;
            }
        }

        var stale = new List<StaleTrip>();
        foreach (TripResult trip in replay.Trips)
        {
            if (trip.PickupTime <= asOf)
            {
                continue;
            }

            var key = new FlightKey(trip.FlightNumber, trip.FlightDate);
            if (!newest.TryGetValue(key, out DateTimeOffset newestAt))
            {
                stale.Add(ToStale(trip, null, StaleReasons.NoUpdate));
                continue;
            }

            if (asOf - newestAt > StaleAge)
            {
                stale.Add(ToStale(trip, newestAt, StaleReasons.OlderThanSixHours));
            }
        }

        return stale;
    }

    // A repeated updateId is the same delivery. The first copy is the one that counts.
    private static List<FlightMessage> FirstDeliveries(IReadOnlyList<FlightMessage> messages)
    {
        var stored = new List<FlightMessage>(messages.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (FlightMessage message in messages)
        {
            if (seen.Add(message.UpdateId))
            {
                stored.Add(message);
            }
        }

        return stored;
    }

    private static void ApplyCancellation(
        TripState trip,
        FlightMessage message,
        List<HistoryEntry> history,
        List<TripMutation> mutations)
    {
        if (trip.Cancelled)
        {
            return;
        }

        history.Add(Entry(trip, message, HistoryChanges.Cancelled, new HistoryValue.Flag(false), new HistoryValue.Flag(true)));
        mutations.Add(new TripMutation(trip.TripId, trip.PickupTime, true));
    }

    private static void ApplyEstimate(
        TripState trip,
        FlightMessage message,
        List<HistoryEntry> history,
        List<TripMutation> mutations)
    {
        bool cancelled = trip.Cancelled;
        if (cancelled)
        {
            history.Add(Entry(trip, message, HistoryChanges.Cancelled, new HistoryValue.Flag(true), new HistoryValue.Flag(false)));
            cancelled = false;
        }

        DateTimeOffset nextPickup = PickupFor(trip.Direction, message);
        if (trip.ManualOverride)
        {
            var kept = new HistoryValue.Clock(trip.PickupTime);
            history.Add(Entry(trip, message, HistoryChanges.Skipped, kept, kept));
            if (trip.Cancelled)
            {
                mutations.Add(new TripMutation(trip.TripId, trip.PickupTime, false));
            }

            return;
        }

        if (!SameInstant(nextPickup, trip.PickupTime))
        {
            history.Add(Entry(
                trip,
                message,
                HistoryChanges.PickupTime,
                new HistoryValue.Clock(trip.PickupTime),
                new HistoryValue.Clock(nextPickup)));
            mutations.Add(new TripMutation(trip.TripId, nextPickup, cancelled));
            return;
        }

        if (trip.Cancelled)
        {
            mutations.Add(new TripMutation(trip.TripId, trip.PickupTime, false));
        }
    }

    private static DateTimeOffset PickupFor(string direction, FlightMessage message)
    {
        if (direction == Directions.AirportToHotel)
        {
            if (message.EstimatedArrival is not DateTimeOffset arrival)
            {
                throw new InvalidOperationException("A scheduled or delayed message needs an estimated arrival.");
            }

            return arrival.AddMinutes(15);
        }

        if (direction == Directions.HotelToAirport)
        {
            if (message.EstimatedDeparture is not DateTimeOffset departure)
            {
                throw new InvalidOperationException("A scheduled or delayed message needs an estimated departure.");
            }

            return departure.AddMinutes(-90);
        }

        throw new InvalidOperationException($"Direction {direction} isn't a pickup direction.");
    }

    private static HistoryEntry Entry(
        TripState trip,
        FlightMessage message,
        string change,
        HistoryValue from,
        HistoryValue to) =>
        new(trip.TripId, message.UpdateId, message.SourceTimestamp, change, from, to);

    private static StaleTrip ToStale(TripResult trip, DateTimeOffset? newest, string reason) =>
        new(trip.TripId, trip.FlightNumber, trip.FlightDate, trip.Direction, trip.PickupTime, newest, reason);

    private static bool SameInstant(DateTimeOffset left, DateTimeOffset right) =>
        left.UtcTicks == right.UtcTicks;

    private sealed class WorkingTrip(TripSeed seed)
    {
        public TripSeed Seed { get; } = seed;

        public DateTimeOffset PickupTime { get; set; } = seed.PickupTime;

        public bool Cancelled { get; set; }

        public List<HistoryEntry> History { get; } = [];

        public TripState ToState() =>
            new(Seed.TripId, Seed.Direction, PickupTime, Seed.ManualOverride, Cancelled);

        public TripResult ToResult() => new(
            Seed.TripId,
            Seed.FlightNumber,
            Seed.FlightDate,
            Seed.Direction,
            Seed.ScheduledFlightTime,
            Seed.PickupTime,
            PickupTime,
            Seed.ManualOverride,
            Cancelled,
            History.ToArray());
    }
}
