namespace Planner.Engine;

/// <summary>How a connection or source stands, in one word. Hue is never the only carrier: the UI adds a mark and the reason.</summary>
public enum StatusState
{
    Ok,
    Warning,
    Failed,
}

/// <summary>The shared status vocabulary (#332, #333): a state and the plain reason behind it. Empty reason when everything is fine.</summary>
public sealed record StatusReport(StatusState State, string Reason)
{
    public static StatusReport Ok(string reason = "") => new(StatusState.Ok, reason);

    public static StatusReport Warning(string reason) => new(StatusState.Warning, reason);

    public static StatusReport Failed(string reason) => new(StatusState.Failed, reason);
}
