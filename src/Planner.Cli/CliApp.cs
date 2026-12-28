using System.Globalization;
using Planner.Core;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;
using Planner.Weather;

namespace Planner.Cli;

public static class CliApp
{
    private const string Usage =
        "Usage: asterly plan --site <name> [--date yyyy-MM-dd] [--data <folder>] [--catalogue <folder>] [--top <n>] "
        + "[--mode nb|bb|both] [--rig <name>] [--weather] [--seeing] [--user-agent <text>] [--json]\n"
        + "       asterly project add|start --target <id> [--name <name>] [--state idea|planned|active|paused|complete|archived] "
        + "[--goal \"Filter=hours,...\"] [--mode narrowband|broadband|both] [--framing single|mosaic] [--rig <name>] [--data <folder>] [--catalogue <folder>]\n"
        + "       asterly project list [--json] [--data <folder>] [--catalogue <folder>]\n"
        + "       asterly project set --name <name> [--state <state>] [--mode narrowband|broadband|both|none] [--framing single|mosaic] "
        + "[--goal \"Filter=hours,...\"] [--rig <name>] [--data <folder>]\n"
        + "       asterly project state --name <name> --state <state> [--data <folder>]\n"
        + "       asterly project archive --name <name> [--data <folder>]\n"
        + "       asterly project progress --name <name> --filter <filter> (--hours <n> | --reset) [--data <folder>]\n"
        + "       asterly project lock --name <name> --rig <rig> [--data <folder>] [--catalogue <folder>]\n"
        + "       asterly project unlock --name <name> [--data <folder>]\n"
        + "       asterly project scan --name <name> [--add <folder>] [--remove <folder>] [--rig <rig>] [--apply] [--data <folder>] [--catalogue <folder>]\n"
        + "       asterly preflight --site <name> --rig <name> [--date yyyy-MM-dd] [--target <id>] [--weather] "
        + "[--template <file>] [--catalogue <folder>] [--data <folder>] [--json]\n"
        + "       asterly export --site <name> --rig <name> [--date yyyy-MM-dd] [--target <id>] [--backup <id> | --no-backup] "
        + "[--flats start|after|none] [--template <file>] [--out <file>] [--catalogue <folder>] [--data <folder>]\n"
        + "       asterly export --polaris (same options as export, no template)\n"
        + "       export also takes [--exposure <s>] [--gain <n>] [--offset <n>] [--binning <n>]: they override the Rig's light frames\n"
        + "       asterly polaris-upload --file <document.json> --host <host> [--port 5000] [--cert-sha256 <hex> | --trust-cert]\n"
        + "       asterly nina-upload --file <sequence.json> [--host localhost] [--port 1888] [--api v2|v3]\n"
        + "       asterly horizon import --site <name> --from <file> [--effective yyyy-MM-dd] [--replace] [--data <folder>]"
        + CredentialCommand.Usage;

    private const string DefaultUserAgent = PlanService.DefaultUserAgent;
    private const int DefaultTop = 10;

    private static readonly HashSet<string> Flags = new() { "--weather", "--seeing", "--replace", "--json", "--no-backup", "--reset", "--polaris", "--trust-cert", "--apply" };

    /// <summary>Exit codes: 0 done, 1 data problem, 2 bad command line.</summary>
    /// <param name="weather">Where forecasts come from when --weather is given; MET Norway when null.</param>
    /// <param name="seeing">Where the seeing forecast comes from when --seeing is given; 7Timer! when null.</param>
    public static int Run(string[] args, TextWriter output, TextWriter error, DateTimeOffset now, IWeatherSource? weather = null, ISeeingSource? seeing = null)
    {
        if (args.Length > 0 && args[0] == "project")
            return RunProject(args.Skip(1).ToArray(), output, error, now);
        if (args.Length > 0 && args[0] == "preflight")
            return RunPreflight(args.Skip(1).ToArray(), output, error, now, weather);
        if (args.Length > 0 && args[0] == "export")
            return RunExport(args.Skip(1).ToArray(), output, error, now);
        if (args.Length > 0 && args[0] == "polaris-upload")
            return RunPolarisUpload(args.Skip(1).ToArray(), output, error);
        if (args.Length > 0 && args[0] == "nina-upload")
            return RunNinaUpload(args.Skip(1).ToArray(), output, error);
        if (args.Length > 0 && args[0] == "horizon")
            return RunHorizon(args.Skip(1).ToArray(), output, error, now);
        if (args.Length > 0 && args[0] == "credential")
            return CredentialCommand.Run(args.Skip(1).ToArray(), output, error, CredentialStores.ForThisSystem(), CredentialCommand.ReadFromConsole);

        if (args.Length == 0 || args[0] != "plan")
        {
            error.WriteLine(Usage);
            return 2;
        }

        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--site", out var siteName))
        {
            error.WriteLine("--site is required.");
            error.WriteLine(Usage);
            return 2;
        }

        DateOnly? date = null;
        if (options.TryGetValue("--date", out var dateText))
        {
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                error.WriteLine($"--date '{dateText}' is not a date; use yyyy-MM-dd.");
                return 2;
            }

            date = parsed;
        }

        var top = DefaultTop;
        if (options.TryGetValue("--top", out var topText) && (!int.TryParse(topText, out top) || top < 1))
        {
            error.WriteLine($"--top '{topText}' is not a positive number.");
            return 2;
        }

        var filter = ModeFilter.All;
        if (options.TryGetValue("--mode", out var modeText) && (!ModeFilters.TryParse(modeText, out filter) || filter == ModeFilter.All))
        {
            error.WriteLine($"--mode '{modeText}' is not nb, bb or both.");
            return 2;
        }

        var userAgent = options.GetValueOrDefault("--user-agent", DefaultUserAgent);
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            error.WriteLine("--user-agent must not be blank; MET Norway requires an identifying User-Agent.");
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);
        var wantWeather = options.ContainsKey("--weather");
        var wantSeeing = options.ContainsKey("--seeing");

        try
        {
            // The same call the app makes: files in, Plan out.
            var result = new PlanService(weather, seeing: seeing)
                .RunAsync(new PlanRequest(
                    DataFolder.Resolve(dataSetting), siteName, now, date, options.GetValueOrDefault("--rig"), catalogueSetting,
                    wantWeather, userAgent, wantSeeing))
                .GetAwaiter().GetResult();

            if (options.ContainsKey("--json"))
            {
                output.WriteLine(JsonOutput.Serialize(PlanJson.From(result, top, filter)));
                return 0;
            }

            Print(
                result.Site, result.Rig, result.Plan, top, result.HaveCatalogue ? null : result.CatalogueFolder, wantWeather,
                result.Forecast, result.ProjectWarnings, output, filter, result.Limits);
            if (wantSeeing)
            {
                var signal = Tonight.Scores(result, null)[1];
                output.WriteLine($"Seeing  {(signal.Value is { } value ? $"{value}/10, {signal.Detail}" : $"not available ({signal.Detail})")}");
                if (result.Seeing?.Snapshot is not null)
                    output.WriteLine(result.Seeing.Attribution);
            }

            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static readonly Dictionary<string, ProjectState> StateNames = new()
    {
        ["idea"] = ProjectState.Idea, ["planned"] = ProjectState.Planned, ["active"] = ProjectState.Active,
        ["paused"] = ProjectState.Paused, ["complete"] = ProjectState.Complete, ["archived"] = ProjectState.Archived,
    };

    private static bool TryReadDate(Dictionary<string, string> options, TextWriter error, out DateOnly? date)
    {
        date = null;
        if (!options.TryGetValue("--date", out var text))
            return true;

        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            error.WriteLine($"--date '{text}' is not a date; use yyyy-MM-dd.");
            return false;
        }

        date = parsed;
        return true;
    }

    /// <summary>asterly preflight: the automatic checks (files and the clock only) and the flats plan.</summary>
    private static int RunPreflight(string[] args, TextWriter output, TextWriter error, DateTimeOffset now, IWeatherSource? weather)
    {
        var options = ParseOptions(args, error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--site", out var siteName) || !options.TryGetValue("--rig", out var rigName))
        {
            error.WriteLine("--site and --rig are required.");
            error.WriteLine(Usage);
            return 2;
        }

        if (!TryReadDate(options, error, out var date))
            return 2;

        var userAgent = options.GetValueOrDefault("--user-agent", DefaultUserAgent);
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            error.WriteLine("--user-agent must not be blank; MET Norway requires an identifying User-Agent.");
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        var data = DataFolder.Resolve(dataSetting);

        try
        {
            // The same call the app makes: files in, Plan out. The flats are planned for one target: the one named,
            // else the best pick that can be imaged at all.
            var result = new PlanService(weather)
                .RunAsync(new PlanRequest(
                    data, siteName, now, date, rigName, options.GetValueOrDefault("--catalogue"), options.ContainsKey("--weather"), userAgent))
                .GetAwaiter().GetResult();

            Pick? chosen;
            if (options.TryGetValue("--target", out var targetId))
            {
                chosen = result.Plan.Picks.FirstOrDefault(p => string.Equals(p.Target.Id, targetId, StringComparison.OrdinalIgnoreCase));
                if (chosen is null)
                {
                    error.WriteLine($"{targetId} is not a candidate: it is not in the catalogue, or the candidate filter leaves it out (star it or start a Project to keep it).");
                    return 1;
                }
            }
            else
            {
                chosen = result.Plan.Picks.FirstOrDefault(p => p.UsableHours > 0);
            }

            var screen = PreflightScreen.For(result, chosen, PreflightContext.Load(data, options.GetValueOrDefault("--template"), now));
            if (options.ContainsKey("--json"))
            {
                output.WriteLine(JsonOutput.Serialize(PreflightJson.From(screen)));
                return 0;
            }

            output.WriteLine(screen.Heading);
            foreach (var check in screen.Checks)
                output.WriteLine(check);

            if (screen.Attribution is { } attribution)
                output.WriteLine(attribution);

            if (screen.Flats.Count > 0)
            {
                output.WriteLine();
                output.WriteLine(screen.Flats[0]);
                foreach (var line in screen.Flats.Skip(1))
                    output.WriteLine(line.StartsWith("Warning: ", StringComparison.Ordinal) ? line : "  " + line);
            }

            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int RunProject(string[] args, TextWriter output, TextWriter error, DateTimeOffset now)
    {
        return args.FirstOrDefault() switch
        {
            "add" or "start" => AddProject(args, output, error),
            "list" => ListProjects(args, output, error),
            "set" => SetProject(args, output, error, stateOnly: false),
            "state" => SetProject(args, output, error, stateOnly: true),
            "archive" => ArchiveProject(args, output, error),
            "progress" => ProjectProgressCommand(args, output, error),
            "scan" => ProjectScanCommand(args, output, error),
            "lock" => LockOrUnlock(args, output, error, now, locking: true),
            "unlock" => LockOrUnlock(args, output, error, now, locking: false),
            _ => UsageError(error),
        };
    }

    /// <summary>asterly export: the NINA sequence for one Night, built from the owner's Asterly template (docs/nina-template.md).</summary>
    private static int RunExport(string[] args, TextWriter output, TextWriter error, DateTimeOffset now)
    {
        var options = ParseOptions(args, error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--site", out var siteName) || !options.TryGetValue("--rig", out var rigName))
        {
            error.WriteLine("--site and --rig are required.");
            error.WriteLine(Usage);
            return 2;
        }

        if (!TryReadDate(options, error, out var date))
            return 2;

        FlatsPlacement? flats = null;
        if (options.TryGetValue("--flats", out var flatsText))
        {
            flats = flatsText switch { "start" => FlatsPlacement.StartOfNight, "after" => FlatsPlacement.AfterCapture, "none" => FlatsPlacement.None, _ => null };
            if (flats is null)
            {
                error.WriteLine($"--flats must be start, after or none, not '{flatsText}'.");
                return 2;
            }
        }

        options.TryGetValue("--data", out var dataSetting);
        var data = DataFolder.Resolve(dataSetting);
        var polaris = options.ContainsKey("--polaris");
        var (state, templatePath) = NinaTemplateFile.Inspect(data, options.GetValueOrDefault("--template"));
        if (!polaris && state is TemplateState.NotProvided or TemplateState.NotFound)
        {
            error.WriteLine(state == TemplateState.NotProvided
                ? $"No NINA template is set up; looked for {templatePath} (and template.asterly.json beside it). Give one with --template."
                : $"The template file {templatePath} was not found.");
            return 1;
        }

        try
        {
            var result = new PlanService()
                .RunAsync(new PlanRequest(data, siteName, now, date, rigName, options.GetValueOrDefault("--catalogue")))
                .GetAwaiter().GetResult();

            var choice = ExportFlow.Choose(
                result, options.GetValueOrDefault("--target"), options.GetValueOrDefault("--backup"), options.ContainsKey("--no-backup"), flats);
            // STN-003: the Rig holds the light frames' exposure, gain, offset and binning; these options override them for this export.
            if (!TryNumber(options, "--exposure", error, out var exposure) || !TryNumber(options, "--gain", error, out var gain)
                || !TryNumber(options, "--offset", error, out var offset) || !TryNumber(options, "--binning", error, out var binning))
                return 2;
            var lightOverride = new LightFrames(exposure, gain is { } g ? (int)g : null, offset is { } o ? (int)o : null, binning is { } b ? (int)b : null);

            // #340: one export per station type behind one interface; --polaris picks the Polaris document, the NINA sequence otherwise.
            var export = StationExports.For(polaris ? StationType.Polaris : StationType.Nina);
            var exported = export.Build(result, choice, new ExportInputs(now.UtcDateTime, export.NeedsTemplate ? File.ReadAllText(templatePath) : null, lightOverride));
            var path = ExportFlow.Save(ExportFlow.PathFor(data, result, choice, options.GetValueOrDefault("--out"), export.FileSuffix), exported);

            foreach (var line in exported.Summary)
                output.WriteLine(line);
            foreach (var warning in exported.Warnings)
                output.WriteLine($"Warning: {warning}");
            foreach (var note in exported.Notes)
                output.WriteLine($"Note: {note}");
            output.WriteLine($"Wrote {path}");
            // The Polaris document is checked by the station itself when it is loaded (polaris-upload).
            if (polaris)
                return 0;

            // #254: the NINA sequence check, on the file just written, read back.
            var sequence = ExportFlow.CheckWritten(path);
            output.WriteLine($"{DetailText.StatusLabel(sequence.Status)} {sequence.Title}: {sequence.Detail}");
            return sequence.Status == CheckStatus.Fail ? 1 : 0;
        }
        catch (ExportException ex)
        {
            foreach (var problem in ex.Problems)
                error.WriteLine(problem);
            return 1;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static bool TryNumber(Dictionary<string, string> options, string name, TextWriter error, out double? value)
    {
        value = null;
        if (!options.TryGetValue(name, out var text))
            return true;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            error.WriteLine($"{name} must be a number, not '{text}'.");
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>
    /// asterly polaris-upload: loads an exported Polaris document into a Polaris station (POL-002). Replaces the loaded sequence when the
    /// sequencer is Idle, never starts it. The password comes from ASTERLY_POLARIS_PASSWORD or a prompt, never from an argument.
    /// </summary>
    private static int RunPolarisUpload(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args, error);
        if (options is null)
            return 2;
        if (!options.TryGetValue("--file", out var file) || !File.Exists(file) || !options.TryGetValue("--host", out var host))
        {
            error.WriteLine("--file must name an exported Polaris document and --host the station.");
            return 2;
        }
        if (!int.TryParse(options.GetValueOrDefault("--port", "5000"), out var port))
        {
            error.WriteLine("--port must be a number.");
            return 2;
        }

        try
        {
            System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file));
        }
        catch (System.Text.Json.JsonException ex)
        {
            error.WriteLine($"Not uploaded: {file} is not JSON ({ex.Message}).");
            return 1;
        }

        var stationPassword = Environment.GetEnvironmentVariable("ASTERLY_POLARIS_PASSWORD");
        if (string.IsNullOrEmpty(stationPassword))
        {
            if (Console.IsInputRedirected)
            {
                error.WriteLine("Set ASTERLY_POLARIS_PASSWORD, or run in a terminal to be asked for the password.");
                return 2;
            }

            Console.Error.Write("Polaris password: ");
            var typed = new System.Text.StringBuilder();
            for (var key = Console.ReadKey(true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(true))
            {
                if (key.Key == ConsoleKey.Backspace && typed.Length > 0)
                    typed.Length--;
                else if (!char.IsControl(key.KeyChar))
                    typed.Append(key.KeyChar);
            }

            Console.Error.WriteLine();
            stationPassword = typed.ToString();
        }

        var instance = new Planner.Export.Polaris.PolarisInstance("cli", host, port);
        var (http, seen) = Planner.Export.Polaris.PolarisApiClient.CreateHttp(options.GetValueOrDefault("--cert-sha256"), options.ContainsKey("--trust-cert"));
        using (http)
        {
            var result = new Planner.Export.Polaris.PolarisApiClient(http)
                .LoadAsync(instance, stationPassword, File.ReadAllText(file), seen).GetAwaiter().GetResult();
            if (!result.Loaded)
            {
                error.WriteLine($"The station did not take the sequence: {result.Reason}");
                if (result.CertificateSha256 is { } fingerprint && !options.ContainsKey("--cert-sha256"))
                    error.WriteLine($"Certificate SHA-256 seen: {fingerprint}. If that is your station, pass --cert-sha256 {fingerprint} (or --trust-cert once).");
                return 1;
            }

            output.WriteLine($"Loaded {file} into Polaris at {host}:{port}. It is not started.");
            if (result.CertificateSha256 is { } sha && !options.ContainsKey("--cert-sha256"))
                output.WriteLine($"Certificate SHA-256: {sha} (pin it with --cert-sha256).");
            foreach (var line in result.Validation)
                output.WriteLine($"Station check: {line}");
            if (result.Validation.Count == 0)
                output.WriteLine("Station check: no errors.");
            return result.Validation.Count == 0 ? 0 : 1;
        }
    }

    /// <summary>asterly nina-upload: loads an exported sequence into a NINA (#308). Replaces the loaded sequence, never starts it.</summary>
    private static int RunNinaUpload(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args, error);
        if (options is null)
            return 2;
        if (!options.TryGetValue("--file", out var file) || !File.Exists(file))
        {
            error.WriteLine("--file must name an exported sequence.");
            return 2;
        }
        if (!int.TryParse(options.GetValueOrDefault("--port", "1888"), out var port))
        {
            error.WriteLine("--port must be a number.");
            return 2;
        }

        var instance = new NinaInstance("cli", options.GetValueOrDefault("--host", "localhost"), port, options.GetValueOrDefault("--api", "v2"));
        var check = ExportFlow.CheckWritten(file);
        if (check.Status == CheckStatus.Fail)
        {
            error.WriteLine($"Not uploaded: {check.Title}: {check.Detail}");
            return 1;
        }

        var result = new NinaApiClient(new HttpClient(), TimeSpan.FromSeconds(30))
            .UploadSequenceAsync(instance, null, File.ReadAllText(file)).GetAwaiter().GetResult();
        if (!result.Loaded)
        {
            error.WriteLine($"NINA did not load the sequence: {result.Reason}");
            return 1;
        }

        output.WriteLine($"Loaded {file} into NINA at {instance.Host}:{instance.Port}. It is not started.");
        return 0;
    }

    /// <summary>asterly horizon import: a NINA horizon file or a Theodolite log becomes a dated Horizon of the Site.</summary>
    private static int RunHorizon(string[] args, TextWriter output, TextWriter error, DateTimeOffset now)
    {
        if (args.FirstOrDefault() != "import")
            return UsageError(error);

        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--site", out var siteName) || !options.TryGetValue("--from", out var from))
        {
            error.WriteLine("--site and --from are required.");
            error.WriteLine(Usage);
            return 2;
        }

        DateOnly? effective = null;
        if (options.TryGetValue("--effective", out var effectiveText))
        {
            if (!DateOnly.TryParseExact(effectiveText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                error.WriteLine($"--effective '{effectiveText}' is not a date; use yyyy-MM-dd.");
                return 2;
            }

            effective = parsed;
        }

        options.TryGetValue("--data", out var dataSetting);
        var data = DataFolder.Resolve(dataSetting);
        if (!File.Exists(from))
        {
            error.WriteLine($"{from} was not found.");
            return 1;
        }

        try
        {
            var imported = HorizonImport.Parse(File.ReadAllText(from));
            var date = effective ?? imported.SuggestedDate ?? DateOnly.FromDateTime(now.UtcDateTime);
            var path = HorizonFile.Add(data, siteName, date, imported.Points, $"{imported.Format}: {Path.GetFileName(from)}", options.ContainsKey("--replace"));
            output.WriteLine($"Imported a {imported.Format} ({imported.Summary}) for site '{siteName}', effective from {date:yyyy-MM-dd}.");
            output.WriteLine(path);
            foreach (var warning in imported.Warnings)
                output.WriteLine($"Warning: {warning}");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int UsageError(TextWriter error)
    {
        error.WriteLine(Usage);
        return 2;
    }

    /// <summary>
    /// asterly project lock / unlock: store the computed mosaic on a mosaic-mode Project so every night uses the same
    /// panels, or remove it again. Never replaces an existing lock; unlock first.
    /// </summary>
    private static int LockOrUnlock(string[] args, TextWriter output, TextWriter error, DateTimeOffset now, bool locking)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--name", out var name))
        {
            error.WriteLine("--name is required.");
            error.WriteLine(Usage);
            return 2;
        }

        if (locking && !options.ContainsKey("--rig"))
        {
            error.WriteLine("--rig is required: the mosaic is computed from the Rig's field of view.");
            error.WriteLine(Usage);
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);
        var data = DataFolder.Resolve(dataSetting);

        try
        {
            var project = ProjectFile.Load(data, name);
            if (!locking)
            {
                if (project.FramingLock is null)
                {
                    error.WriteLine($"Project '{name}' has no framing lock.");
                    return 1;
                }

                ProjectFile.SetFramingLock(data, name, null);
                output.WriteLine($"Removed the framing lock from project '{name}'; its mosaic is computed afresh again.");
                return 0;
            }

            if (project.FramingMode != FramingMode.Mosaic)
            {
                error.WriteLine($"Project '{name}' is not in mosaic mode; set \"framing\": \"mosaic\" in its file first.");
                return 1;
            }

            if (project.FramingLock is { } existing)
            {
                error.WriteLine($"Project '{name}' is already locked (since {existing.LockedOn:yyyy-MM-dd}); run project unlock first.");
                return 1;
            }

            var rig = RigFile.Load(data, options["--rig"]);
            var target = Catalogue(catalogueSetting, out _, out _).FirstOrDefault(c => c.Id == project.TargetId);
            if (target is null)
            {
                error.WriteLine($"{project.TargetId} is not a candidate: it is not in the catalogue (and is not MOON).");
                return 1;
            }

            var mosaic = Mosaic.For(rig, target, ThresholdsFile.Load(data));
            if (mosaic is null)
            {
                error.WriteLine($"{target.Id} has no known size, so there is no mosaic to lock.");
                return 1;
            }

            var lockedOn = DateOnly.FromDateTime(now.UtcDateTime);
            ProjectFile.SetFramingLock(data, name, mosaic.ToLock(lockedOn));
            output.WriteLine(
                $"Locked a {mosaic.Columns} x {mosaic.Rows} mosaic ({mosaic.Panels.Count} panels) on project '{name}' "
                + $"in {Path.Combine(data, "projects", name + ".json")}");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>asterly project add / start: any candidate (or the Moon) becomes a Project file the owner can then edit.</summary>
    private static int AddProject(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--target", out var targetId))
        {
            error.WriteLine("--target is required.");
            error.WriteLine(Usage);
            return 2;
        }

        var state = ProjectState.Planned;
        if (options.TryGetValue("--state", out var stateText) && !StateNames.TryGetValue(stateText.ToLowerInvariant(), out state))
        {
            error.WriteLine($"--state '{stateText}' is not known (use {string.Join(", ", StateNames.Keys)}).");
            return 2;
        }

        if (!TryReadGoals(options, error, out var goals)
            || !TryReadMode(options, error, out var mode, out _)
            || !TryReadFraming(options, error, out var framing))
            return 2;

        options.TryGetValue("--name", out var name);
        if (name is not null && !ProjectFile.IsValidName(name))
        {
            error.WriteLine($"--name '{name}' is not allowed; use lower-case letters, digits, '-' and '_'.");
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);

        try
        {
            var service = new ProjectService(DataFolder.Resolve(dataSetting), Catalogue(catalogueSetting, out _, out _));
            var outcome = service.Start(targetId, name, state, goals, mode, framing ?? FramingMode.SingleFrame, options.GetValueOrDefault("--rig"));
            output.WriteLine($"Created {outcome.Path} ({state.ToString().ToLowerInvariant()}). Edit it to add hour goals and progress.");
            foreach (var warning in outcome.Warnings)
                output.WriteLine($"Warning: {warning}");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>asterly project list: every project with its target, state, goals and progress.</summary>
    private static int ListProjects(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);

        try
        {
            var list = new ProjectService(DataFolder.Resolve(dataSetting), Catalogue(catalogueSetting, out _, out _)).List();
            if (options.ContainsKey("--json"))
            {
                output.WriteLine(JsonOutput.Serialize(list.Select(p => new
                {
                    name = p.Name,
                    target = p.TargetId,
                    targetName = p.TargetName,
                    state = p.State.ToString().ToLowerInvariant(),
                    mode = p.Mode?.ToString().ToLowerInvariant(),
                    framing = p.Framing == FramingMode.Mosaic ? "mosaic" : "single",
                    framingLocked = p.FramingLocked,
                    doneFraction = p.DoneFraction,
                    completeSuggested = p.CompleteSuggested,
                    goals = p.Goals.Select(g => new { filter = g.Filter, goalHours = g.GoalHours, hours = g.Hours, manual = g.Manual }),
                })));
                return 0;
            }

            if (list.Count == 0)
                output.WriteLine("No projects.");
            foreach (var p in list)
            {
                var goals = p.Goals.Count == 0
                    ? "no hour goals"
                    : string.Join(", ", p.Goals.Select(g => $"{g.Filter} {g.Hours.ToString("0.#", CultureInfo.InvariantCulture)} of {g.GoalHours.ToString("0.#", CultureInfo.InvariantCulture)} h"));
                var target = p.TargetName is null ? p.TargetId : $"{p.TargetId} {p.TargetName}";
                output.WriteLine($"{p.Name}  {p.State.ToString().ToLowerInvariant()}  {target}  {goals}{(p.CompleteSuggested ? "  (every goal reached: consider Complete)" : "")}");
            }

            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>asterly project set / state: change fields of an existing project file in place.</summary>
    private static int SetProject(string[] args, TextWriter output, TextWriter error, bool stateOnly)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--name", out var name) || (stateOnly && !options.ContainsKey("--state")))
        {
            error.WriteLine(stateOnly ? "--name and --state are required." : "--name is required.");
            error.WriteLine(Usage);
            return 2;
        }

        ProjectState? state = null;
        if (options.TryGetValue("--state", out var stateText))
        {
            if (!StateNames.TryGetValue(stateText.ToLowerInvariant(), out var parsed))
            {
                error.WriteLine($"--state '{stateText}' is not known (use {string.Join(", ", StateNames.Keys)}).");
                return 2;
            }

            state = parsed;
        }

        if (!TryReadGoals(options, error, out var goals) || !TryReadMode(options, error, out var mode, out var clearMode)
            || !TryReadFraming(options, error, out var framing))
            return 2;

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);

        try
        {
            var service = new ProjectService(DataFolder.Resolve(dataSetting), Catalogue(catalogueSetting, out _, out _));
            var outcome = service.Change(
                name,
                new ProjectChange(state, mode, clearMode, framing, options.ContainsKey("--goal") ? goals : null),
                options.GetValueOrDefault("--rig"));
            output.WriteLine($"Updated {outcome.Path}");
            foreach (var warning in outcome.Warnings)
                output.WriteLine($"Warning: {warning}");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>asterly project archive: the project is Archived; its file stays.</summary>
    private static int ArchiveProject(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--name", out var name))
        {
            error.WriteLine("--name is required.");
            error.WriteLine(Usage);
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        try
        {
            var outcome = new ProjectService(DataFolder.Resolve(dataSetting), Array.Empty<Target>()).Archive(name);
            output.WriteLine($"Archived {outcome.Path} (the file stays).");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>asterly project progress: manual hours for one filter of a project (kept in the overrides), or --reset to the file's.</summary>
    private static int ProjectProgressCommand(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--name", out var name) || !options.TryGetValue("--filter", out var filter))
        {
            error.WriteLine("--name and --filter are required.");
            error.WriteLine(Usage);
            return 2;
        }

        var reset = options.ContainsKey("--reset");
        var hours = 0.0;
        if (!reset && (!options.TryGetValue("--hours", out var hoursText)
            || !double.TryParse(hoursText, NumberStyles.Float, CultureInfo.InvariantCulture, out hours) || hours < 0 || hours > 10000))
        {
            error.WriteLine("--hours must be a number from 0 to 10000 (or use --reset).");
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        try
        {
            var service = new ProjectService(DataFolder.Resolve(dataSetting), Array.Empty<Target>());
            if (reset)
                service.ResetProgress(name, filter);
            else
                service.SetProgress(name, filter, hours);
            output.WriteLine(reset ? $"Reset {filter} on project '{name}' to the file's value." : $"Set {filter} on project '{name}' to {hours.ToString("0.##", CultureInfo.InvariantCulture)} h (manual).");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// asterly project scan (#310): reads the headers in the project's remembered folders (plus --add, minus --remove) and prints what it
    /// found; --apply keeps it as the project's frame list. Files in the folders are only read.
    /// </summary>
    private static int ProjectScanCommand(string[] args, TextWriter output, TextWriter error)
    {
        var options = ParseOptions(args.Skip(1).ToArray(), error);
        if (options is null)
            return 2;

        if (!options.TryGetValue("--name", out var name))
        {
            error.WriteLine("--name is required.");
            error.WriteLine(Usage);
            return 2;
        }

        options.TryGetValue("--data", out var dataSetting);
        options.TryGetValue("--catalogue", out var catalogueSetting);
        options.TryGetValue("--rig", out var rig);
        try
        {
            ProjectFile.Load(DataFolder.Resolve(dataSetting), name);   // a project that does not exist is a data problem
            var scan = new ProjectScan(DataFolder.Resolve(dataSetting), Catalogue(catalogueSetting, out _, out _));
            var folders = scan.Folders(name).Select(f => f.Path).ToList();
            if (options.TryGetValue("--add", out var added))
                folders.Add(Path.GetFullPath(added));
            if (options.TryGetValue("--remove", out var removed))
                folders.RemoveAll(f => string.Equals(f, removed, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(f, Path.GetFullPath(removed), StringComparison.OrdinalIgnoreCase));
            if (folders.Count == 0 && removed is null)
            {
                error.WriteLine($"Project '{name}' has no folders yet; give one with --add <folder>.");
                return 2;
            }

            // Only an added folder is read; the remembered ones are read again unless one is being removed.
            var preview = scan.Preview(name, folders, rig, removed is null ? null : f => false);
            output.WriteLine(preview.Summary + ".");
            foreach (var folder in preview.Folders)
                output.WriteLine($"  {folder.Path}: {folder.StateText}");
            foreach (var filter in preview.Filters)
                output.WriteLine($"  {filter.Filter}: {filter.Text}");
            foreach (var reason in preview.SkippedByReason)
                output.WriteLine($"  Skipped {reason}");
            if (options.ContainsKey("--apply"))
                output.WriteLine($"Applied: the frame list is in {scan.Apply(preview)}. No file in the folders was changed.");
            else
                output.WriteLine("Nothing applied (add --apply to keep it).");
            return 0;
        }
        catch (DataFileException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static bool TryReadGoals(Dictionary<string, string> options, TextWriter error, out List<HourGoal> goals)
    {
        goals = new List<HourGoal>();
        if (!options.TryGetValue("--goal", out var goalText))
            return true;

        var (parsed, problem) = ProjectGoals.Parse(goalText);
        goals = parsed;
        if (problem is not null)
            error.WriteLine($"--goal {problem}");
        return problem is null;
    }

    private static bool TryReadMode(Dictionary<string, string> options, TextWriter error, out ImagingModeChoice? mode, out bool clear)
    {
        mode = null;
        clear = false;
        if (!options.TryGetValue("--mode", out var text))
            return true;

        switch (text.ToLowerInvariant())
        {
            case "narrowband": mode = ImagingModeChoice.Narrowband; return true;
            case "broadband": mode = ImagingModeChoice.Broadband; return true;
            case "both": mode = ImagingModeChoice.Both; return true;
            case "none": clear = true; return true;
            default:
                error.WriteLine($"--mode '{text}' is not known (use narrowband, broadband, both or none).");
                return false;
        }
    }

    private static bool TryReadFraming(Dictionary<string, string> options, TextWriter error, out FramingMode? framing)
    {
        framing = null;
        if (!options.TryGetValue("--framing", out var text))
            return true;

        switch (text.ToLowerInvariant())
        {
            case "single": framing = FramingMode.SingleFrame; return true;
            case "mosaic": framing = FramingMode.Mosaic; return true;
            default:
                error.WriteLine($"--framing '{text}' is not known (use single or mosaic).");
                return false;
        }
    }
    private static List<Target> Catalogue(string? catalogueSetting, out bool haveCatalogue, out string catalogueFolder) =>
        PlanService.Catalogue(catalogueSetting, out haveCatalogue, out catalogueFolder);

    private static string DefaultWeatherCache() => PlanService.DefaultWeatherCache();

    private static Dictionary<string, string>? ParseOptions(string[] args, TextWriter error)
    {
        var options = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--"))
            {
                error.WriteLine($"Unexpected argument '{args[i]}'.");
                error.WriteLine(Usage);
                return null;
            }

            if (Flags.Contains(args[i]))
            {
                options[args[i]] = "true";
                continue;
            }

            if (i + 1 >= args.Length)
            {
                error.WriteLine($"{args[i]} needs a value.");
                error.WriteLine(Usage);
                return null;
            }

            options[args[i]] = args[++i];
        }

        return options;
    }

    private static void Print(
        Site site, Rig? rig, Plan plan, int top, string? missingCatalogue, bool weatherRequested, WeatherResult? forecast,
        IReadOnlyList<string> projectWarnings, TextWriter output, ModeFilter modeFilter = ModeFilter.All, Thresholds? thresholds = null)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(site.TimeZone);
        string Local(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string Times(IReadOnlyList<DateTime> utc) => utc.Count == 0 ? "none" : string.Join(", ", utc.Select(Local));

        var night = plan.Night;
        output.WriteLine($"Night {night.Night.LocalDate:yyyy-MM-dd} at {site.Name} ({site.TimeZone})");

        if (night.DuskUtc is { } dusk && night.DawnUtc is { } dawn)
        {
            if (night.NarrowbandOnly)
                output.WriteLine(
                    $"No usable astronomical night (the Sun only reaches {night.LowestSunAltitudeDeg:0.0} degrees): narrowband only.");
            output.WriteLine($"Dusk  {Local(dusk)}  (nautical, narrowband from here)");
            if (night is { AstronomicalDuskUtc: { } astroDusk, AstronomicalDawnUtc: { } astroDawn })
            {
                output.WriteLine($"Astronomical dusk  {Local(astroDusk)}  (broadband from here)");
                output.WriteLine($"Astronomical dawn  {Local(astroDawn)}");
            }
            output.WriteLine($"Dawn  {Local(dawn)}  (nautical)");
        }
        else
        {
            output.WriteLine(
                $"No dark: the Sun only reaches {night.LowestSunAltitudeDeg:0.0} degrees below the horizon.");
        }

        output.WriteLine(
            $"Moon  {night.Moon.PhaseName}, {night.Moon.IlluminationPercent.ToString("0", CultureInfo.InvariantCulture)}% lit at local midnight");
        output.WriteLine($"Moonrise  {Times(night.Moon.RiseUtc)}");
        output.WriteLine($"Moonset   {Times(night.Moon.SetUtc)}");

        PrintConditions(plan.Conditions, weatherRequested, forecast, Local, output);

        if (rig is not null)
        {
            var (width, height) = FieldOfView.For(rig);
            output.WriteLine(
                $"Rig {rig.Name}: field of view {width.ToString("0.00", CultureInfo.InvariantCulture)} x {height.ToString("0.00", CultureInfo.InvariantCulture)} degrees");
        }

        foreach (var warning in projectWarnings)
            output.WriteLine(warning);

        if (missingCatalogue is not null)
        {
            output.WriteLine($"No catalogue at {missingCatalogue}; use --catalogue to rank targets.");
            return;
        }

        // The rank is the place in the full Score list, so a filtered list keeps the numbers of the unfiltered one.
        var ranked = plan.Picks.Where(p => p.UsableHours > 0).Select((pick, index) => (pick, rank: index + 1)).ToList();
        var shown = ranked.Where(r => ModeFilters.Matches(modeFilter, r.pick)).Take(top).ToList();
        if (night.DuskUtc is null || shown.Count == 0)
        {
            if (night.DuskUtc is not null && ranked.Count > 0)
                output.WriteLine(ModeFilters.EmptyText(modeFilter));
            return;
        }

        var altitude = site.HorizonFor(night.Night.LocalDate) is null
            ? $"above {site.MinAltitudeDeg:0} degrees"
            : $"above the horizon profile, at least {(thresholds ?? Thresholds.Default).HorizonFloorDeg:0} degrees";
        output.WriteLine();
        output.WriteLine($"Targets by Score ({altitude}, windows of 60 minutes or more; NB narrowband, BB broadband without Moon-blocked time):");
        for (var i = 0; i < shown.Count; i++)
        {
            var (pick, rank) = shown[i];
            var name = pick.Target.Name is { } n ? $" {n}" : "";
            var windows = string.Join(", ", pick.Windows.Select(w => $"{Clock(w.StartUtc)}-{Clock(w.EndUtc)}"));
            var mode = pick.Both ? "NB+BB" : pick.Mode == ImagingMode.Narrowband ? "NB" : "BB";
            var score = pick.Score.ToString("0.0", CultureInfo.InvariantCulture);
            output.WriteLine(
                $"{rank,3}  {pick.Target.Id,-9}{name}  Score {score}  {pick.UsableHours.ToString("0.0", CultureInfo.InvariantCulture)} h {mode} {windows}");
            output.WriteLine($"       why: {pick.Why}");
            if (pick.NeedsFilter is { } kind)
                output.WriteLine($"       filter: needs a {FilterRoles.KindName(kind)} filter, and the Rig has none");
            if (pick.MeridianCrossingUtc is { } crossing)
                output.WriteLine($"       meridian: crosses {Local(crossing)}");
            if (pick.Framing is { } framing)
                output.WriteLine($"       frame: {PickText.FramingLine(framing, pick.Breakdown?.FramingPart)}");
            if (pick.Project is { } project)
                output.WriteLine($"       project: {PickText.ProjectLine(project, named: true)}");
            if (pick.Mosaic is { } mosaic)
            {
                output.WriteLine($"       mosaic: {DetailText.MosaicSummary(mosaic)}");
                foreach (var panel in mosaic.Panels)
                    output.WriteLine($"         panel {DetailText.PanelText(panel)}");
            }
            foreach (var segment in pick.Segments)
            {
                var segmentMode = segment.Mode == ImagingMode.Narrowband ? "NB" : "BB";
                var filter = segment.FilterName ?? FilterRoles.DisplayName(segment.Role);
                output.WriteLine($"         {segmentMode} {Clock(segment.StartUtc)}-{Clock(segment.EndUtc)}  {filter}: {segment.Reason}");
            }
        }

        string Clock(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private static void PrintConditions(
        ConditionsReport conditions, bool weatherRequested, WeatherResult? forecast, Func<DateTime, string> local, TextWriter output)
    {
        if (!conditions.WeatherAvailable)
        {
            var why = !weatherRequested ? "no forecast requested; use --weather" : forecast?.Problem ?? "no forecast";
            output.WriteLine($"Weather  not available ({why}); plan rests on astronomy alone");
        }
        else if (conditions.Verdict is { } verdict)
        {
            var label = verdict.Level switch { VerdictLevel.Go => "Go", VerdictLevel.Marginal => "Marginal", _ => "No-go" };
            output.WriteLine($"Verdict  {label}");
            foreach (var reason in verdict.Reasons)
                output.WriteLine($"  {reason}");
            if (verdict.LongestClearStartUtc is { } from && verdict.LongestClearEndUtc is { } to)
                output.WriteLine($"  Longest clear stretch: {local(from)} to {local(to)}");
        }

        foreach (var warning in conditions.Warnings)
            output.WriteLine($"Warning  {warning.Message}, from {local(warning.FirstHourUtc)}");

        if (forecast is not null)
            output.WriteLine(forecast.Attribution);
    }
}

