using System.Globalization;
using System.Reflection;
using Planner.Engine;

namespace Planner.Engine.Tests;

public class ThresholdsTests
{
    private static IEnumerable<Type> RulesClasses() =>
        typeof(Site).Assembly.GetTypes().Where(t => t.IsPublic && t.IsAbstract && t.IsSealed && t.Name.EndsWith("Rules", StringComparison.Ordinal));

    [Fact]
    [Trait("Requirement", "ENG-004")]
    public void The_engine_has_threshold_classes_and_they_are_the_ones_we_know()
    {
        // Guards the guard: the checks below prove nothing if no Rules class is found, and a new one must be looked at here.
        Assert.Equal(
            new[] { "BackupRules", "ConditionsRules", "FlatsRules", "FramingRules", "MoonRules", "MosaicRules", "PreflightRules", "ScoreRules", "SkyDarknessRules" },
            RulesClasses().Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Requirement", "ENG-004")]
    public void Thresholds_are_constants_that_the_owner_cannot_change_at_run_time()
    {
        foreach (var type in RulesClasses())
        {
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

            foreach (var field in members.OfType<FieldInfo>().Where(f => !f.Name.Contains('<')))
                Assert.True(field.IsLiteral || field.IsInitOnly, $"{type.Name}.{field.Name} is a field that can be assigned");

            foreach (var property in members.OfType<PropertyInfo>())
                Assert.True(property.GetSetMethod(nonPublic: true) is null, $"{type.Name}.{property.Name} has a setter");
        }
    }

    [Fact]
    [Trait("Requirement", "ENG-004")]
    public void Every_numeric_threshold_is_written_down_in_the_thresholds_document()
    {
        var document = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "v1-thresholds.md"));
        var missing = new List<string>();

        foreach (var type in RulesClasses())
        {
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(f => f.IsLiteral))
            {
                if (field.GetRawConstantValue() is not (int or double))
                    continue;

                var value = Convert.ToDouble(field.GetRawConstantValue(), CultureInfo.InvariantCulture);
                // The same number may be written as 0.20 or 20%, 60 min or 1 h; accept any of the plain spellings.
                var spellings = new[] { value, value * 100, value / 60, value * 60 }
                    .Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)).Distinct().ToList();
                if (!spellings.Any(s => document.Contains(s, StringComparison.Ordinal)))
                    missing.Add($"{type.Name}.{field.Name} = {value}");
            }
        }

        Assert.True(missing.Count == 0, "thresholds not found in docs/v1-thresholds.md: " + string.Join(", ", missing));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Asterly.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Asterly.sln was not found above the test folder");
    }
}
