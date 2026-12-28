using Planner.Engine;

namespace Planner.Weather;

/// <summary>
/// The outcome of asking for weather. A failure is a normal outcome, not an exception: Snapshot is null and Problem
/// says why. The attribution must be shown to the user whenever forecast data is used. Kept is true when the latest request failed
/// (Problem says why) and Snapshot is the last good answer of this session, kept in its place (#73).
/// </summary>
public sealed record WeatherResult(ConditionsSnapshot? Snapshot, string? Problem, string Attribution, bool FromCache, bool Kept = false);

public interface IWeatherSource
{
    Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default);
}
