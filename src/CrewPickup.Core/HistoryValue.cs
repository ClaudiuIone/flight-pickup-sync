namespace CrewPickup.Core;

public abstract record HistoryValue
{
    private HistoryValue()
    {
    }

    public sealed record Clock(DateTimeOffset Value) : HistoryValue;

    public sealed record Flag(bool Value) : HistoryValue;

    public static string Encode(HistoryValue value) => value switch
    {
        Flag flag => flag.Value ? "true" : "false",
        Clock clock => InstantFormat.Format(clock.Value),
        _ => throw new InvalidOperationException("History value is neither a flag nor an instant."),
    };

    public static HistoryValue Decode(string change, string text)
    {
        if (change == HistoryChanges.Cancelled)
        {
            if (text == "true")
            {
                return new Flag(true);
            }

            if (text == "false")
            {
                return new Flag(false);
            }

            throw new InvalidOperationException("A cancelled history value must be true or false.");
        }

        if (!InstantFormat.TryParseUtc(text, out DateTimeOffset instant))
        {
            throw new InvalidOperationException("A pickup history value must be a UTC instant.");
        }

        return new Clock(instant);
    }
}
