using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrewPickup.Api;
using CrewPickup.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace CrewPickup.Tests;

public sealed class PostgresApiTests
{
    [SkippableFact]
    public async Task Api_against_postgres_matches_the_named_trips_and_the_stale_list()
    {
        Skip.IfNot(DockerIsInstalled(), "Docker isn't installed on this machine.");

        await using var postgres = new PostgreSqlBuilder("postgres:16")
            .WithDatabase("crewpickup")
            .WithUsername("crewpickup")
            .WithPassword("crewpickup")
            .Build();
        await postgres.StartAsync();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", postgres.GetConnectionString());
            builder.UseSetting("Data:TripsPath", SampleFiles.Trips);
            builder.UseSetting("Data:SkipDatabase", "false");
        });
        using HttpClient client = factory.CreateClient();

        IReadOnlyList<FlightMessage> messages = FlightFile.Load(SampleFiles.Updates);
        foreach (FlightMessage message in messages)
        {
            HttpResponseMessage response = await client.PostAsync(
                "/webhooks/flight-update",
                new StringContent(JsonSerializer.Serialize(message, JsonOptions()), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        JsonElement t1001 = await client.GetFromJsonAsync<JsonElement>("/trips/T1001");
        Assert.Equal("2027-01-14T18:25:00Z", t1001.GetProperty("pickupTime").GetString());
        Assert.Equal(1, t1001.GetProperty("history").GetArrayLength());

        JsonElement t1004 = await client.GetFromJsonAsync<JsonElement>("/trips/T1004");
        Assert.Equal("2027-01-14T12:30:00Z", t1004.GetProperty("pickupTime").GetString());
        Assert.Equal(2, t1004.GetProperty("history").GetArrayLength());

        JsonElement t1006 = await client.GetFromJsonAsync<JsonElement>("/trips/T1006");
        Assert.Equal("2027-01-14T18:20:00Z", t1006.GetProperty("pickupTime").GetString());
        Assert.True(t1006.GetProperty("manualOverride").GetBoolean());
        Assert.Equal(2, t1006.GetProperty("history").GetArrayLength());

        JsonElement t1009 = await client.GetFromJsonAsync<JsonElement>("/trips/T1009");
        Assert.Equal("2027-01-14T19:00:00Z", t1009.GetProperty("pickupTime").GetString());
        Assert.False(t1009.GetProperty("cancelled").GetBoolean());
        Assert.Equal(0, t1009.GetProperty("history").GetArrayLength());

        JsonElement t1016 = await client.GetFromJsonAsync<JsonElement>("/trips/T1016");
        Assert.True(t1016.GetProperty("cancelled").GetBoolean());
        Assert.Equal("2027-01-14T18:00:00Z", t1016.GetProperty("pickupTime").GetString());
        Assert.Equal(JsonValueKind.True, t1016.GetProperty("history")[0].GetProperty("to").ValueKind);

        JsonElement stale = await client.GetFromJsonAsync<JsonElement>("/trips/stale?asOf=2027-01-14T20:00:00Z");
        IReadOnlyList<StaleTrip> expected = FlightRules.FindStale(
            TripFile.Load(SampleFiles.Trips).Select(load => load.ToSeed()).ToList(),
            messages,
            Sample.At("2027-01-14T20:00:00Z"),
            StaleWindow.Default);
        Assert.Equal(
            expected.Select(trip => trip.TripId),
            stale.GetProperty("trips").EnumerateArray().Select(row => row.GetProperty("tripId").GetString()));
    }

    private static bool DockerIsInstalled()
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(Path.Combine(folder, "docker.exe")) || File.Exists(Path.Combine(folder, "docker")))
            {
                return true;
            }
        }

        return false;
    }

    private static JsonSerializerOptions JsonOptions()
    {
        var options = new JsonSerializerOptions();
        CrewJson.Apply(options);
        return options;
    }
}
