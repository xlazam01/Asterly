using System.Text.Json;

namespace Planner.Data;

/// <summary>Reading fields from JSON data files with errors that name the field, shared by every file type.</summary>
internal static class JsonFields
{
    public static JsonDocument Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new DataFileException($"not valid JSON ({ex.Message})");
        }
    }

    public static bool Has(JsonElement parent, string property) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out _);

    public static string String(JsonElement parent, string property)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new DataFileException($"{property} is missing or not text");

        return value.GetString()!;
    }

    public static double Number(JsonElement parent, string property, double min, double max)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.Number)
            throw new DataFileException($"{property} is missing or not a number");

        var number = value.GetDouble();
        if (number < min || number > max)
            throw new DataFileException($"{property} {number} is outside {min} to {max}");

        return number;
    }

    public static JsonElement Object(JsonElement parent, string property)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.Object)
            throw new DataFileException($"{property} is missing or not an object");

        return value;
    }

    public static JsonElement Array(JsonElement parent, string property)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.Array)
            throw new DataFileException($"{property} is missing or not a list");

        return value;
    }

    public static bool Bool(JsonElement parent, string property, bool fallback)
    {
        if (!Has(parent, property))
            return fallback;

        var value = parent.GetProperty(property);
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new DataFileException($"{property} must be true or false");
    }

    /// <summary>A text value that must be one of the given names (case-insensitive), or the fallback when absent.</summary>
    public static T Choice<T>(JsonElement parent, string property, IReadOnlyDictionary<string, T> choices, T fallback)
    {
        if (!Has(parent, property))
            return fallback;

        return Choice(parent, property, choices);
    }

    public static T Choice<T>(JsonElement parent, string property, IReadOnlyDictionary<string, T> choices)
    {
        var text = String(parent, property);
        return choices.TryGetValue(text.ToLowerInvariant(), out var value)
            ? value
            : throw new DataFileException($"{property} '{text}' is not known (use {string.Join(", ", choices.Keys)})");
    }
}
