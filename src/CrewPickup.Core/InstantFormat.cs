using System.Globalization;

namespace CrewPickup.Core;

public static class InstantFormat
{
    public static string Format(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        if (utc.Ticks % TimeSpan.TicksPerSecond == 0)
        {
            return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
    }

    public static DateTimeOffset ParseUtc(string text)
    {
        if (!TryParseUtc(text, out DateTimeOffset instant))
        {
            throw new FormatException($"'{text}' isn't a UTC instant.");
        }

        return instant;
    }

    public static bool TryParseUtc(string? text, out DateTimeOffset instant)
    {
        instant = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!HasZeroOffset(trimmed))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset parsed))
        {
            return false;
        }

        if (parsed.Offset != TimeSpan.Zero)
        {
            return false;
        }

        instant = parsed.ToUniversalTime();
        return true;
    }

    public static bool TryParseDate(string? text, out DateOnly date)
    {
        return DateOnly.TryParseExact(
            text,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static bool HasZeroOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z'))
        {
            return true;
        }

        return text.EndsWith("+00:00", StringComparison.Ordinal)
            || text.EndsWith("-00:00", StringComparison.Ordinal)
            || text.EndsWith("+0000", StringComparison.Ordinal)
            || text.EndsWith("-0000", StringComparison.Ordinal)
            || text.EndsWith("+00", StringComparison.Ordinal)
            || text.EndsWith("-00", StringComparison.Ordinal);
    }
}
