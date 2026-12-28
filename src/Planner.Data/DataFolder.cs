namespace Planner.Data;

public static class DataFolder
{
    public const string Default = "astro-data";

    public static string Resolve(string? setting) => string.IsNullOrWhiteSpace(setting) ? Default : setting;
}
