using System.Globalization;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Weather;

/// <summary>
/// Turns a MET Norway locationforecast 2.0 "complete" (or "compact") response into the engine's hourly Conditions snapshot.
/// The service uses 1-hour steps first and then 6-hour steps (with the odd shorter one in between); a coarser step is
/// expanded to hourly entries that hold that step's values, because the engine expects exactly one hour per entry.
/// </summary>
public static class MetNorwayForecast
{
    private const int MaxHoldHours = 6;

    public static ConditionsSnapshot Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new WeatherException("the forecast is not valid JSON", ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("properties", out var properties)
                || properties.ValueKind != JsonValueKind.Object
                || !properties.TryGetProperty("timeseries", out var series)
                || series.ValueKind != JsonValueKind.Array)
                throw new WeatherException("the response has no forecast time series");

            var steps = series.EnumerateArray().Select(ReadStep).OrderBy(s => s.StartUtc).ToList();
            if (steps.Count == 0)
                throw new WeatherException("the forecast time series is empty");

            var hours = new List<HourlyConditions>();
            for (var i = 0; i < steps.Count; i++)
            {
                // A step is held until the next one, but for no longer than the service's own coarsest step; a longer
                // gap stays missing rather than being filled with values that were never forecast.
                var length = i + 1 < steps.Count
                    ? Math.Clamp((int)Math.Round((steps[i + 1].StartUtc - steps[i].StartUtc).TotalHours), 1, MaxHoldHours)
                    : 1;
                for (var h = 0; h < length; h++)
                    hours.Add(steps[i].Conditions with { HourStartUtc = steps[i].StartUtc.AddHours(h) });
            }

            return new ConditionsSnapshot(hours.DistinctBy(h => h.HourStartUtc).ToList(), IssuedAt(properties));
        }
    }

    private sealed record Step(DateTime StartUtc, HourlyConditions Conditions);

    /// <summary>When MET Norway issued the forecast (properties.meta.updated_at), or null if it does not say.</summary>
    private static DateTime? IssuedAt(JsonElement properties) =>
        properties.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object
        && meta.TryGetProperty("updated_at", out var updated) && updated.ValueKind == JsonValueKind.String
        && DateTime.TryParse(updated.GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var issued)
            ? issued
            : null;

    private static Step ReadStep(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("time", out var timeElement) || timeElement.ValueKind != JsonValueKind.String
            || !DateTime.TryParse(timeElement.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var start))
            throw new WeatherException("a forecast step has no valid time");

        if (!entry.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("instant", out var instant) || instant.ValueKind != JsonValueKind.Object
            || !instant.TryGetProperty("details", out var details) || details.ValueKind != JsonValueKind.Object)
            throw new WeatherException($"the step at {timeElement.GetString()} has no instant details");

        double Value(string name) =>
            details.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetDouble()
                : throw new WeatherException($"the step at {timeElement.GetString()} has no {name}");

        double? Optional(string name) =>
            details.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        return new Step(start, new HourlyConditions(
            start,
            Value("cloud_area_fraction"),
            Value("air_temperature"),
            Value("relative_humidity"),
            Value("wind_speed"),
            RainPerHour(data),
            Optional("wind_speed_of_gust"),
            Optional("dew_point_temperature"),
            Optional("cloud_area_fraction_low"),
            Optional("cloud_area_fraction_medium"),
            Optional("cloud_area_fraction_high"),
            Optional("wind_from_direction"),
            Optional("air_pressure_at_sea_level"),
            Optional("fog_area_fraction")));
    }

    /// <summary>
    /// Millimetres of rain in an hour of this step: the one-hour amount, or the six-hour amount spread evenly. Nothing is claimed
    /// (zero) when the step gives no amount, as the engine only acts on rain the service forecast.
    /// </summary>
    private static double RainPerHour(JsonElement data)
    {
        double? Amount(string block) =>
            data.TryGetProperty(block, out var b) && b.ValueKind == JsonValueKind.Object
            && b.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object
            && d.TryGetProperty("precipitation_amount", out var p) && p.ValueKind == JsonValueKind.Number
                ? p.GetDouble()
                : null;

        return Amount("next_1_hours") ?? Amount("next_6_hours") / 6.0 ?? 0.0;
    }
}
