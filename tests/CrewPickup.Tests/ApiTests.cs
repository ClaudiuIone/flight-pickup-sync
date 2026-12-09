using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrewPickup;
using CrewPickup.Api;
using CrewPickup.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CrewPickup.Tests;

public sealed class ApiTests
{
    [Fact]
    public async Task Malformed_post_stores_nothing_and_a_bad_retry_does_not_replace_the_first_body()
    {
        await using PickupApiFactory factory = NewFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage malformed = await Post(client, """
            {"updateId":"U1","flightNumber":"UA100","flightDate":"2027-01-14","status":"DELAYED","scheduledDeparture":"2027-01-14T12:00:00Z","scheduledArrival":"2027-01-14T14:00:00Z","estimatedDeparture":null,"estimatedArrival":"2027-01-14T14:00:00Z","sourceTimestamp":"2027-01-14T08:00:00Z"}
            """);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(0, factory.Store.MessageCount);

        HttpResponseMessage applied = await Post(client, """
            {"updateId":"U1","flightNumber":"UA100","flightDate":"2027-01-14","status":"DELAYED","scheduledDeparture":"2027-01-14T12:00:00Z","scheduledArrival":"2027-01-14T14:00:00Z","estimatedDeparture":"2027-01-14T15:00:00Z","estimatedArrival":"2027-01-14T16:00:00Z","sourceTimestamp":"2027-01-14T08:00:00Z"}
            """);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal("", await applied.Content.ReadAsStringAsync());

        HttpResponseMessage retry = await Post(client, """
            {"updateId":"U1","status":"NOPE"}
            """);
        Assert.Equal(HttpStatusCode.BadRequest, retry.StatusCode);
        Assert.Equal(1, factory.Store.MessageCount);

        JsonElement trip = await client.GetFromJsonAsync<JsonElement>("/trips/T1");
        Assert.Equal("2027-01-14T13:30:00Z", trip.GetProperty("pickupTime").GetString());
        Assert.Single(trip.GetProperty("history").EnumerateArray());
    }

    [Fact]
    public async Task Unknown_trip_health_and_bad_asOf_are_rejected()
    {
        await using PickupApiFactory factory = NewFactory();
        using HttpClient client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/trips/missing")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/health")).StatusCode);

        HttpResponseMessage swagger = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        JsonElement document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        JsonElement paths = document.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/webhooks/flight-update", out _));
        Assert.True(paths.TryGetProperty("/trips/{tripId}", out _));
        Assert.True(paths.TryGetProperty("/trips/stale", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/trips/stale")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/trips/stale?asOf=2027-01-14T20:00:00")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/trips/stale?asOf=2027-01-14T22:00:00%2B02:00")).StatusCode);

        HttpResponseMessage zeroOffset = await client.GetAsync("/trips/stale?asOf=2027-01-14T20:00:00%2B00:00");
        Assert.Equal(HttpStatusCode.OK, zeroOffset.StatusCode);
        JsonElement body = await zeroOffset.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2027-01-14T20:00:00Z", body.GetProperty("asOf").GetString());
        Assert.Equal(0, body.GetProperty("trips").GetArrayLength());
    }

    [Fact]
    public async Task Http_feed_matches_the_rules_and_the_json_contract()
    {
        IReadOnlyList<TripLoad> loads = TripFile.Load(SampleFiles.Trips);
        IReadOnlyList<FlightMessage> messages = FlightFile.Load(SampleFiles.Updates);
        SyncSnapshot replay = FlightRules.Replay(loads.Select(load => load.ToSeed()).ToList(), messages);
        await using PickupApiFactory factory = NewFactory(loads);
        using HttpClient client = factory.CreateClient();
        IReadOnlyList<string> raw = FlightFeed.ReadRawMessages(await File.ReadAllTextAsync(SampleFiles.Updates));
        foreach (string body in raw)
        {
            HttpResponseMessage response = await Post(client, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        foreach (TripResult expected in replay.Trips)
        {
            HttpResponseMessage response = await client.GetAsync($"/trips/{expected.TripId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            JsonElement trip = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(
                ["cancelled", "direction", "flightDate", "flightNumber", "history", "manualOverride", "pickupTime", "scheduledFlightTime", "tripId"],
                trip.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
            Assert.Equal(expected.PickupTime, InstantFormat.ParseUtc(trip.GetProperty("pickupTime").GetString()!));
            Assert.Equal(expected.Cancelled, trip.GetProperty("cancelled").GetBoolean());
            Assert.Equal(expected.History.Count, trip.GetProperty("history").GetArrayLength());
            Assert.EndsWith("Z", trip.GetProperty("pickupTime").GetString());
        }

        JsonElement t1004 = await client.GetFromJsonAsync<JsonElement>("/trips/T1004");
        JsonElement[] history = t1004.GetProperty("history").EnumerateArray().ToArray();
        Assert.Equal("2027-01-14T12:15:00Z", history[0].GetProperty("from").GetString());
        Assert.Equal("2027-01-14T12:40:00Z", history[0].GetProperty("to").GetString());
        Assert.Equal("2027-01-14T12:30:00Z", history[1].GetProperty("to").GetString());

        JsonElement t1016 = await client.GetFromJsonAsync<JsonElement>("/trips/T1016");
        JsonElement cancelled = t1016.GetProperty("history")[0];
        Assert.Equal(JsonValueKind.False, cancelled.GetProperty("from").ValueKind);
        Assert.Equal(JsonValueKind.True, cancelled.GetProperty("to").ValueKind);
        Assert.Equal("cancelled", cancelled.GetProperty("change").GetString());

        string before = await client.GetStringAsync("/trips/T1004");
        HttpResponseMessage duplicate = await Post(client, raw.First(body => body.Contains("\"U0015\"", StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Equal(before, await client.GetStringAsync("/trips/T1004"));

        JsonElement stale = await client.GetFromJsonAsync<JsonElement>("/trips/stale?asOf=2027-01-14T20:00:00Z");
        IReadOnlyList<StaleTrip> fromRules = FlightRules.FindStale(loads.Select(load => load.ToSeed()).ToList(), messages, Sample.At("2027-01-14T20:00:00Z"), StaleWindow.Default);
        JsonElement[] rows = stale.GetProperty("trips").EnumerateArray().ToArray();
        Assert.Equal(fromRules.Select(trip => trip.TripId), rows.Select(row => row.GetProperty("tripId").GetString()));
        Assert.Equal(JsonValueKind.Null, rows.Single(row => row.GetProperty("tripId").GetString() == "T1041").GetProperty("newestUpdateAt").ValueKind);
        Assert.Equal("2027-01-15T17:15:00Z", rows.Single(row => row.GetProperty("tripId").GetString() == "T1041").GetProperty("pickupTime").GetString());

        JsonElement empty = await client.GetFromJsonAsync<JsonElement>("/trips/stale?asOf=2027-02-01T00:00:00Z");
        Assert.Equal(0, empty.GetProperty("trips").GetArrayLength());
    }

    private static PickupApiFactory NewFactory(IReadOnlyList<TripLoad>? loads = null)
    {
        loads ??=
        [
            new TripLoad(
                "T1",
                "UA100",
                new DateOnly(2027, 1, 14),
                Directions.HotelToAirport,
                Sample.At("2027-01-14T13:30:00Z"),
                Sample.At("2027-01-14T12:00:00Z"),
                false,
                "MKT",
                "AIR",
                "Hotel",
                2),
        ];
        return new PickupApiFactory(InMemoryCrewPickupStore.FromLoads(loads));
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string json) =>
        client.PostAsync("/webhooks/flight-update", new StringContent(json, Encoding.UTF8, "application/json"));

    private sealed class PickupApiFactory(InMemoryCrewPickupStore store) : WebApplicationFactory<Program>
    {
        public InMemoryCrewPickupStore Store { get; } = store;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Data:SkipDatabase", "true");
            builder.UseSetting(
                "ConnectionStrings:Postgres",
                "Host=127.0.0.1;Port=1;Database=crewpickup;Username=crewpickup;Password=crewpickup");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICrewPickupStore>();
                services.AddSingleton<ICrewPickupStore>(Store);
            });
        }
    }
}
