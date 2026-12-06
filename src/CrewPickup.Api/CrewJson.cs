using System.Text.Json;
using System.Text.Json.Serialization;
using CrewPickup.Core;

namespace CrewPickup.Api;

public static class CrewJson
{
    public static void Apply(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.Converters.Add(new UtcInstantJsonConverter());
        options.Converters.Add(new HistoryValueJsonConverter());
    }
}

public sealed class UtcInstantJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String || !InstantFormat.TryParseUtc(reader.GetString(), out DateTimeOffset instant))
        {
            throw new JsonException("Instant must be UTC.");
        }

        return instant;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(InstantFormat.Format(value));
    }
}

public sealed class HistoryValueJsonConverter : JsonConverter<HistoryValue>
{
    public override HistoryValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.True => new HistoryValue.Flag(true),
            JsonTokenType.False => new HistoryValue.Flag(false),
            JsonTokenType.String when InstantFormat.TryParseUtc(reader.GetString(), out DateTimeOffset instant) =>
                new HistoryValue.Clock(instant),
            _ => throw new JsonException("History value must be a boolean or a UTC instant."),
        };
    }

    public override void Write(Utf8JsonWriter writer, HistoryValue value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case HistoryValue.Flag flag:
                writer.WriteBooleanValue(flag.Value);
                break;
            case HistoryValue.Clock clock:
                writer.WriteStringValue(InstantFormat.Format(clock.Value));
                break;
            default:
                throw new JsonException("History value must be a boolean or a UTC instant.");
        }
    }
}
