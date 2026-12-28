namespace Planner.Engine;

/// <summary>
/// A Night is identified by the local date on which it starts. The engine works in UTC only, so the caller
/// resolves that date to the UTC instant of local noon; the Night is searched for 24 hours from there.
/// </summary>
public sealed record Night(DateOnly LocalDate, DateTime SearchStartUtc);
