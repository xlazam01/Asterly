namespace Planner.App.ViewModels;

/// <summary>One file on Today's Outputs card (#397): the name, the time it was written and whether the plan has changed since.</summary>
public sealed record OutputEntry(string Name, string Path, string Time, bool Older)
{
    /// <summary>"▲ older than the plan" or empty; a shape and words, not a hue.</summary>
    public string OlderText => Older ? "▲ older than the plan" : "";
}
