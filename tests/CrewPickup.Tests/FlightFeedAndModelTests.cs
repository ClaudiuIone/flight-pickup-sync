using System.Net;
using CrewPickup;
using CrewPickup.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CrewPickup.Tests;

public sealed class FlightFeedTests
{
    [Fact]
    public void Reader_keeps_file_order()
    {
        const string json = """
            [
              {"updateId":"B","sourceTimestamp":"2027-01-14T10:00:00Z"},
              {"updateId":"A","sourceTimestamp":"2027-01-14T01:00:00Z"}
            ]
            """;
        IReadOnlyList<string> bodies = FlightFeed.ReadRawMessages(json);
        Assert.Contains("\"updateId\":\"B\"", bodies[0], StringComparison.Ordinal);
        Assert.Contains("\"updateId\":\"A\"", bodies[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Poster_stops_when_a_response_is_not_200()
    {
        var handler = new RecordingHandler(failOn: 2);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        int code = await FlightFeed.PostAsync(client, ["{\"a\":1}", "{\"a\":2}", "{\"a\":3}"], CancellationToken.None);
        Assert.Equal(1, code);
        Assert.Equal(["{\"a\":1}", "{\"a\":2}"], handler.Bodies);
    }

    [Fact]
    public async Task Poster_returns_zero_after_every_200()
    {
        var handler = new RecordingHandler(failOn: 0);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        int code = await FlightFeed.PostAsync(client, ["{\"a\":1}", "{\"a\":2}"], CancellationToken.None);
        Assert.Equal(0, code);
        Assert.Equal(2, handler.Bodies.Count);
    }

    private sealed class RecordingHandler(int failOn) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            HttpStatusCode status = Bodies.Count == failOn ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
            return new HttpResponseMessage(status);
        }
    }
}

public sealed class ModelTests
{
    [Fact]
    public void Schema_uses_primary_keys_and_does_not_add_foreign_keys_or_other_indexes()
    {
        DbContextOptions<CrewPickupDb> options = new DbContextOptionsBuilder<CrewPickupDb>()
            .UseNpgsql("Host=localhost;Database=crewpickup;Username=crewpickup;Password=crewpickup")
            .Options;
        using var db = new CrewPickupDb(options);
        string[] tables = db.Model.GetEntityTypes().Select(entity => entity.GetTableName() ?? "").OrderBy(name => name).ToArray();
        Assert.Equal(["flight_messages", "flights", "trip_history", "trips"], tables);

        foreach (IEntityType entity in db.Model.GetEntityTypes())
        {
            Assert.Empty(entity.GetForeignKeys());
            foreach (IIndex index in entity.GetIndexes())
            {
                Assert.True(index.IsUnique);
            }
        }
    }
}
