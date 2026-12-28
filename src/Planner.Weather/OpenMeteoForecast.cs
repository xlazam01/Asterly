using System.Globalization;
using System.Text.Json;

namespace Planner.Weather;

/// <summary>A forecast model Open-Meteo serves: its API identifier and the name Asterly shows.</summary>
public sealed record CloudModel(string Id, string Name);

/// <summary>One hour of one model's cloud cover in percent; a layer is null where the model does not give it for the hour.</summary>
public sealed record ModelCloudHour(DateTime HourStartUtc, double Total, double? Low, double? Mid, double? High);

/// <summary>One model's hours. A model that does not reach as far as the others simply has fewer hours (ICON-D2 ends after about two days).</summary>
public sealed record ModelForecast(CloudModel Model, IReadOnlyList<ModelCloudHour> Hours);

/// <summary>The cloud cover of every model Open-Meteo answered for, and when the answer was fetched.</summary>
public sealed record ModelsSnapshot(IReadOnlyList<ModelForecast> Models, DateTime FetchedUtc);

/// <summary>
/// The outcome of asking for the other models' cloud (#237): a failure is a normal outcome, with Snapshot null and Problem saying why.
/// Kept is true when the latest request failed and Snapshot is an earlier answer kept in its place (#73). The models are shown beside
/// MET Norway's forecast only: they never change a verdict, a score or a level (COND-010).
/// </summary>
public sealed record ModelsResult(ModelsSnapshot? Snapshot, string? Problem, string Attribution, bool FromCache, bool Kept = false);

public interface IModelsSource
{
    Task<ModelsResult> GetAsync(Engine.Site site, CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns an Open-Meteo forecast answer for several models (hourly cloud_cover, _low, _mid, _high, each suffixed with the model's
/// identifier, times in GMT) into one cloud series per model. An hour a model gives no total for is past its range and is left out.
/// </summary>
public static class OpenMeteoForecast
{
    private static readonly string[] Variables = { "cloud_cover", "cloud_cover_low", "cloud_cover_mid", "cloud_cover_high" };

    public static ModelsSnapshot Parse(string json, IReadOnlyList<CloudModel> models, DateTime fetchedUtc)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new WeatherException("the model forecast is not valid JSON", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new WeatherException("the model forecast is not a JSON object");
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.True)
                throw new WeatherException(root.TryGetProperty("reason", out var reason) && reason.ValueKind == JsonValueKind.String
                    ? $"Open-Meteo refused the request: {reason.GetString()}"
                    : "Open-Meteo refused the request");
            if (!root.TryGetProperty("hourly", out var hourly) || hourly.ValueKind != JsonValueKind.Object
                || !hourly.TryGetProperty("time", out var timeArray) || timeArray.ValueKind != JsonValueKind.Array)
                throw new WeatherException("the model forecast has no hourly times");

            var times = new List<DateTime>();
            foreach (var t in timeArray.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.String
                    || !DateTime.TryParseExact(t.GetString(), "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time))
                    throw new WeatherException("the model forecast has a time that is not an ISO hour");
                times.Add(DateTime.SpecifyKind(time, DateTimeKind.Utc));
            }

            var result = new List<ModelForecast>();
            foreach (var model in models)
            {
                var series = Variables.Select(v => Series(hourly, $"{v}_{model.Id}", times.Count)).ToArray();
                if (series[0] is not { } total)
                    continue;   // the model is not in the answer

                var hours = new List<ModelCloudHour>();
                for (var i = 0; i < times.Count; i++)
                    if (total[i] is { } cloud)
                        hours.Add(new ModelCloudHour(times[i], cloud, series[1]?[i], series[2]?[i], series[3]?[i]));
                if (hours.Count > 0)
                    result.Add(new ModelForecast(model, hours));
            }

            if (result.Count == 0)
                throw new WeatherException("the model forecast holds no cloud cover for any model");
            return new ModelsSnapshot(result, fetchedUtc);
        }
    }

    private static double?[]? Series(JsonElement hourly, string name, int count)
    {
        if (!hourly.TryGetProperty(name, out var array))
            return null;
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() != count)
            throw new WeatherException($"the model forecast's {name} does not match its times");

        var values = new double?[count];
        var i = 0;
        foreach (var value in array.EnumerateArray())
        {
            values[i++] = value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number when value.GetDouble() is var v && v >= 0 && v <= 100 => v,
                _ => throw new WeatherException($"the model forecast's {name} holds a value that is not a cloud cover in percent"),
            };
        }

        return values;
    }
}
