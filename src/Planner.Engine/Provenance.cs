namespace Planner.Engine;

/// <summary>
/// Where a value came from: computed, files, station (read from the active Station, #340), manual, or catalogue (copied from the parts
/// catalogue, #342, CAT-004; the version it came from is kept beside it). A manual value is never silently overwritten and can be reset.
/// Older files that say "nina" read as Station.
/// </summary>
public enum Source { Computed, Files, Station, Manual, Catalogue }

public sealed record Sourced<T>(T Value, Source Source);
