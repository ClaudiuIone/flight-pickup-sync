using System.Globalization;
using System.Text.Json;

namespace CrewPickup.Core;

public static class DataFiles
{
    public static string Resolve(string configured, string contentRoot)
    {
        if (Path.IsPathRooted(configured))
        {
            return configured;
        }

        string inContent = Path.Combine(contentRoot, configured);
        if (File.Exists(inContent))
        {
            return inContent;
        }

        string inWorkingDirectory = Path.Combine(Directory.GetCurrentDirectory(), configured);
        if (File.Exists(inWorkingDirectory))
        {
            return inWorkingDirectory;
        }

        return FindWalkingUp(configured);
    }

    private static string FindWalkingUp(string relativePath)
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                string candidate = Path.GetFullPath(Path.Combine(dir.FullName, relativePath));
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        throw new FileNotFoundException($"Couldn't find {relativePath}.", relativePath);
    }
}

public static class TripFile
{
    public static IReadOnlyList<TripLoad> Load(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("trips.json must be a JSON array.");
        }

        var loads = new List<TripLoad>();
        int index = 0;
        foreach (JsonElement element in document.RootElement.EnumerateArray())
        {
            index++;
            loads.Add(Read(element, index));
        }

        return loads;
    }

    private static TripLoad Read(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Trip {index} isn't an object.");
        }

        string tripId = RequiredString(element, "tripId", index);
        string flightNumber = RequiredString(element, "flightNumber", index);
        string direction = RequiredString(element, "direction", index);
        if (direction is not (Directions.AirportToHotel or Directions.HotelToAirport))
        {
            throw new InvalidOperationException($"Trip {tripId} has an unknown direction.");
        }

        if (!element.TryGetProperty("flightDate", out JsonElement dateProperty)
            || !InstantFormat.TryParseDate(dateProperty.GetString(), out DateOnly flightDate))
        {
            throw new InvalidOperationException($"Trip {tripId} has a flight date that doesn't parse.");
        }

        return new TripLoad(
            tripId,
            flightNumber,
            flightDate,
            direction,
            RequiredInstant(element, "scheduledFlightTime", tripId),
            RequiredInstant(element, "pickupTime", tripId),
            RequiredBool(element, "manualOverride", tripId),
            OptionalString(element, "market", tripId),
            OptionalString(element, "airport", tripId),
            OptionalString(element, "hotel", tripId),
            OptionalInt(element, "crewCount", tripId));
    }

    private static string RequiredString(JsonElement element, string name, int index)
    {
        if (!element.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"Trip {index} is missing {name}.");
        }

        string? text = property.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"Trip {index} is missing {name}.");
        }

        return text;
    }

    private static DateTimeOffset RequiredInstant(JsonElement element, string name, string tripId)
    {
        if (!element.TryGetProperty(name, out JsonElement property)
            || property.ValueKind != JsonValueKind.String
            || !InstantFormat.TryParseUtc(property.GetString(), out DateTimeOffset instant))
        {
            throw new InvalidOperationException($"Trip {tripId} has a {name} that doesn't parse.");
        }

        return instant;
    }

    private static bool RequiredBool(JsonElement element, string name, string tripId)
    {
        if (!element.TryGetProperty(name, out JsonElement property)
            || property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidOperationException($"Trip {tripId} is missing {name}.");
        }

        return property.GetBoolean();
    }

    private static string? OptionalString(JsonElement element, string name, string tripId)
    {
        if (!element.TryGetProperty(name, out JsonElement property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"Trip {tripId} has a {name} that isn't text.");
        }

        return property.GetString();
    }

    private static int? OptionalInt(JsonElement element, string name, string tripId)
    {
        if (!element.TryGetProperty(name, out JsonElement property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out int value))
        {
            throw new InvalidOperationException($"Trip {tripId} has a {name} that isn't an integer.");
        }

        return value;
    }
}

public static class FlightFile
{
    public static IReadOnlyList<FlightMessage> Load(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("flight_updates.json must be a JSON array.");
        }

        var messages = new List<FlightMessage>();
        int index = 0;
        foreach (JsonElement element in document.RootElement.EnumerateArray())
        {
            index++;
            if (!MessageValidator.TryParse(element, out FlightMessage message))
            {
                throw new InvalidOperationException($"Message {index.ToString(CultureInfo.InvariantCulture)} in flight_updates.json is malformed.");
            }

            messages.Add(message);
        }

        return messages;
    }
}
