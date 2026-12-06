using System.Net;
using System.Text;
using System.Text.Json;

namespace CrewPickup;

public static class FlightFeed
{
    public static IReadOnlyList<string> ReadRawMessages(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("flight_updates.json must be a JSON array.");
        }

        var bodies = new List<string>();
        foreach (JsonElement element in document.RootElement.EnumerateArray())
        {
            bodies.Add(element.GetRawText());
        }

        return bodies;
    }

    public static async Task<int> PostAsync(
        HttpClient client,
        IReadOnlyList<string> bodies,
        CancellationToken cancellationToken)
    {
        for (int index = 0; index < bodies.Count; index++)
        {
            using var content = new StringContent(bodies[index], Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await client.PostAsync("/webhooks/flight-update", content, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                await Console.Error.WriteLineAsync(
                    $"POST /webhooks/flight-update returned {(int)response.StatusCode} for message {index + 1} of {bodies.Count}.");
                return 1;
            }
        }

        return 0;
    }
}
