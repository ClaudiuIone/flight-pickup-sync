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
            if (File.Exists(Path.Combine(dir.FullName, "trips.json"))
                && File.Exists(Path.Combine(dir.FullName, "flight_updates.json")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("The trip and flight files weren't found.");
    }
}
