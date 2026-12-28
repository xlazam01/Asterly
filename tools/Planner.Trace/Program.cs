using Planner.Trace;

var requirementsPath = args.Length > 0 ? args[0] : Path.Combine("specs", "requirements.csv");
var testsRoot = args.Length > 1 ? args[1] : "tests";

if (!File.Exists(requirementsPath) || !Directory.Exists(testsRoot))
{
    Console.Error.WriteLine($"Usage: trace [requirements.csv] [tests-folder]. Not found: {requirementsPath} or {testsRoot}");
    return 2;
}

var requirements = RequirementList.Parse(File.ReadAllLines(requirementsPath));
var testedIds = Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories)
    .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
    .SelectMany(path => TestScanner.FindRequirementIds(File.ReadAllText(path)))
    .Distinct();

var problems = TraceChecker.Check(requirements, testedIds);
foreach (var problem in problems)
    Console.Error.WriteLine(problem);

var active = requirements.Count(r => r.Status == RequirementStatus.Active);
Console.WriteLine($"Requirements: {requirements.Count} ({active} active). Problems: {problems.Count}.");
return problems.Count == 0 ? 0 : 1;
