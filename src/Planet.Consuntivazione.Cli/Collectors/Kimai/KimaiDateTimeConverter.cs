using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Planet.Consuntivazione.Collectors.Kimai;

/// <summary>
/// Kimai writes offsets without a colon (<c>2026-12-14T08:00:00+0100</c>), which
/// System.Text.Json rejects. This accepts both that and the standard form.
/// </summary>
internal sealed class KimaiDateTimeConverter : JsonConverter<DateTimeOffset>
{
    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"];

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? throw new JsonException("Expected a date-time string.");

        // "+0100" -> "+01:00"
        if (text.Length > 5 && text[^5] is '+' or '-' && text[^3] != ':')
            text = text.Insert(text.Length - 2, ":");

        return DateTimeOffset.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw new JsonException($"Unrecognised Kimai date-time: {text}");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
}
