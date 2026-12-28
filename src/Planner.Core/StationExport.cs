using Planner.Engine;
using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.Core;

/// <summary>What an export needs besides the plan and the choice: the clock, the owner's template when the format fills one, a light-frame override.</summary>
/// <param name="TemplateText">The NINA template's text; only the NINA export reads it.</param>
/// <param name="LightOverride">Light-frame settings that win over the Rig's for this export (STN-003).</param>
public sealed record ExportInputs(DateTime NowUtc, string? TemplateText = null, LightFrames? LightOverride = null);

/// <summary>
/// One export format per station type behind one interface (#340): the station's type decides the file, the app and the command line
/// only ask for "the export of the active station". <c>Planner.Export.Nina</c> stays the NINA format; the Polaris document lives beside it.
/// </summary>
public interface IStationExport
{
    StationType Type { get; }

    /// <summary>Added to the file name before ".json", so a Polaris document never replaces the NINA file of the same night and target (STN-004).</summary>
    string FileSuffix { get; }

    /// <summary>What the file is, in words, for the Export screen.</summary>
    string FormatText { get; }

    /// <summary>The export fills in the owner's NINA template, so it cannot be made without one.</summary>
    bool NeedsTemplate { get; }

    ExportResult Build(PlanResult result, ExportChoice choice, ExportInputs inputs);

    /// <summary>The check of the written file read back, or null when the station checks the file itself when it is loaded.</summary>
    PreflightCheck? CheckWritten(string path);
}

/// <summary>The export of each station type; a missing station exports the NINA sequence, as before #309.</summary>
public static class StationExports
{
    public static readonly IStationExport Nina = new NinaStationExport();
    public static readonly IStationExport Polaris = new PolarisStationExport();

    public static IStationExport For(StationType? type) => type == StationType.Polaris ? Polaris : Nina;

    private sealed class NinaStationExport : IStationExport
    {
        public StationType Type => StationType.Nina;

        public string FileSuffix => "";

        public string FormatText => "NINA sequence, filled into your template";

        public bool NeedsTemplate => true;

        public ExportResult Build(PlanResult result, ExportChoice choice, ExportInputs inputs) =>
            NinaExporter.Export(new ExportRequest(
                inputs.TemplateText ?? throw new ExportException(new[] { "The NINA export needs the template's text." }),
                result.Site, result.Rig!, result.Plan.Night.Night.LocalDate, result.Plan.Night.DuskFor(choice.Primary)!.Value,
                choice.Primary, choice.Backup, choice.Flats, result.Limits, inputs.LightOverride));

        public PreflightCheck? CheckWritten(string path) => ExportFlow.CheckWritten(path);
    }

    private sealed class PolarisStationExport : IStationExport
    {
        public StationType Type => StationType.Polaris;

        public string FileSuffix => ExportFlow.PolarisSuffix;

        public string FormatText => "Polaris document, built from the plan (no template)";

        public bool NeedsTemplate => false;

        /// <summary>The same export as a Polaris sequence document (POL-001), built from the plan with no template.</summary>
        public ExportResult Build(PlanResult result, ExportChoice choice, ExportInputs inputs) =>
            PolarisExporter.Export(new PolarisRequest(
                result.Site, result.Rig!, result.Plan.Night.Night.LocalDate, result.Plan.Night.DuskFor(choice.Primary)!.Value,
                choice.Primary, choice.Backup, choice.Flats, inputs.NowUtc, null, result.Limits, inputs.LightOverride));

        // The station checks the document itself when it is loaded (polaris-upload).
        public PreflightCheck? CheckWritten(string path) => null;
    }
}
