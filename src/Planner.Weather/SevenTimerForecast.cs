using System.Globalization;
using System.Text.Json;

namespace Planner.Weather;

/// <summary>One block of the seeing forecast. Seeing and Transparency are 7Timer! levels from 1 (best) to 8 (worst).</summary>
public sealed record SeeingPoint(DateTime StartUtc, DateTime EndUtc, int Seeing, int Transparency);

public sealed record SeeingSnapshot(IReadOnlyList<SeeingPoint> Points, DateTime? IssuedUtc);

/// <summary>
/// The outcome of asking for seeing: a failure is a normal outcome, with Snapshot null and Problem saying why. Kept is true when the
/// latest request failed and Snapshot is the last good answer of this session (#73).
/// </summary>
public sealed record SeeingResult(SeeingSnapshot? Snapshot, string? Problem, string Attribution, bool FromCache, bool Kept = false);

public interface ISeeingSource
{
    Task<SeeingResult> GetAsync(Engine.Site site, CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns a 7Timer! ASTRO answer (product=astro, output=json) into seeing blocks. The service gives a point every 3 hours,
/// counted in hours after the model run (init); its documentation does not say whether a point is the start, middle or end of
/// its period, so each is taken as centred on its time (an assumption, see docs/research/weather-extras.md).
/// </summary>
public static class SevenTimerForecast
{
    private static readonly TimeSpan HalfStep = TimeSpan.FromMinutes(90);

    public static SeeingSnapshot Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new WeatherException("the seeing forecast is not valid JSON", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("dataseries", out var series) || series.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("init", out var initElement) || initElement.ValueKind != JsonValueKind.String)
                throw new WeatherException("the response has no seeing data series");

            if (!DateTime.TryParseExact(initElement.GetString(), "yyyyMMddHH", CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var init))
                throw new WeatherException("the seeing forecast has no valid start time");

            var points = new List<SeeingPoint>();
            foreach (var entry in series.EnumerateArray())
            {
                var hours = Level(entry, "timepoint", 0, 400);
                var at = init.AddHours(hours);
                points.Add(new SeeingPoint(at - HalfStep, at + HalfStep, Level(entry, "seeing", 1, 8), Level(entry, "transparency", 1, 8)));
            }

            if (points.Count == 0)
                throw new WeatherException("the seeing forecast is empty");

            return new SeeingSnapshot(points.OrderBy(p => p.StartUtc).ToList(), init);
        }
    }

    private static int Level(JsonElement entry, string name, int min, int max) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var value) && value >= min && value <= max
            ? value
            : throw new WeatherException($"a seeing entry has no valid {name}");
}
