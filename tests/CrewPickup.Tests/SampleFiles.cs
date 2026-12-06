namespace CrewPickup.Tests;

internal static class SampleFiles
{
    public static string Root { get; } = FindRoot();

    public static string Trips => Path.Combine(Root, "trips.json");

    public static string Updates => Path.Combine(Root, "flight_updates.json");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string assignment = Path.Combine(dir.FullName, "assignment");
            if (File.Exists(Path.Combine(assignment, "trips.json"))
                && File.Exists(Path.Combine(assignment, "flight_updates.json")))
            {
                return assignment;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("The trip and flight files weren't found.");
    }
}
