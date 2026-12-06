using System.Text.Json;

namespace CrewPickup.Core;

public static class MessageValidator
{
    public static bool TryParse(JsonElement body, out FlightMessage message)
    {
        message = null!;
        if (body.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!TryRequiredString(body, "updateId", out string updateId)
            || !TryRequiredString(body, "flightNumber", out string flightNumber)
            || !TryDate(body, "flightDate", out DateOnly flightDate)
            || !TryStatus(body, out string status)
            || !TryInstant(body, "sourceTimestamp", required: true, out DateTimeOffset? source)
            || !TryInstant(body, "scheduledDeparture", required: true, out DateTimeOffset? scheduledDeparture)
            || !TryInstant(body, "scheduledArrival", required: true, out DateTimeOffset? scheduledArrival)
            || !TryInstant(body, "estimatedDeparture", FlightStatuses.UsesFormula(status), out DateTimeOffset? estimatedDeparture)
            || !TryInstant(body, "estimatedArrival", FlightStatuses.UsesFormula(status), out DateTimeOffset? estimatedArrival))
        {
            return false;
        }

        message = new FlightMessage(
            updateId,
            flightNumber,
            flightDate,
            status,
            scheduledDeparture,
            scheduledArrival,
            estimatedDeparture,
            estimatedArrival,
            source!.Value);
        return true;
    }

    private static bool TryRequiredString(JsonElement body, string name, out string value)
    {
        value = "";
        if (!body.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? text = property.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        value = text;
        return true;
    }

    private static bool TryDate(JsonElement body, string name, out DateOnly date)
    {
        date = default;
        if (!body.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return InstantFormat.TryParseDate(property.GetString(), out date);
    }

    private static bool TryStatus(JsonElement body, out string status)
    {
        status = "";
        if (!TryRequiredString(body, "status", out string text) || !FlightStatuses.IsKnown(text))
        {
            return false;
        }

        status = text;
        return true;
    }

    private static bool TryInstant(JsonElement body, string name, bool required, out DateTimeOffset? value)
    {
        value = null;
        if (!body.TryGetProperty(name, out JsonElement property) || property.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return !required;
        }

        if (property.ValueKind != JsonValueKind.String
            || !InstantFormat.TryParseUtc(property.GetString(), out DateTimeOffset instant))
        {
            return false;
        }

        value = instant;
        return true;
    }
}
