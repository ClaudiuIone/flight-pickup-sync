using CrewPickup;
using CrewPickup.Core;

string baseUrl = args.Length > 0
    ? args[0]
    : Environment.GetEnvironmentVariable("FLIGHTFEED_BASE_URL") ?? "http://localhost:8080";
string configuredPath = args.Length > 1
    ? args[1]
    : Environment.GetEnvironmentVariable("FLIGHTFEED_UPDATES_PATH") ?? "assignment/flight_updates.json";

try
{
    string path = DataFiles.Resolve(configuredPath, Directory.GetCurrentDirectory());
    string json = await File.ReadAllTextAsync(path);
    IReadOnlyList<string> bodies = FlightFeed.ReadRawMessages(json);
    using var client = new HttpClient
    {
        BaseAddress = new Uri(baseUrl),
        Timeout = TimeSpan.FromSeconds(30),
    };
    return await FlightFeed.PostAsync(client, bodies, CancellationToken.None);
}
catch (Exception exception)
{
    await Console.Error.WriteLineAsync(exception.Message);
    return 1;
}
