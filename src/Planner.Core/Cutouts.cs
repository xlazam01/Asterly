using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// One survey cutout asked of CDS hips2fits: where, how big, how turned, how many pixels, and of which survey (its CDS HiPS ID,
/// #326; DSS2 colour unless another is chosen) (docs/research/hips2fits.md).
/// </summary>
public sealed record CutoutRequest(double RaDeg, double DecDeg, double FovDeg, int WidthPx, int HeightPx, double RotationDeg,
    string Survey = "CDS/P/DSS2/color")
{
    public const string PrimaryHost = "alasky.cds.unistra.fr";
    public const string MirrorHost = "alaskybis.cds.unistra.fr";

    /// <summary>The survey asked for, with its name and credit.</summary>
    public SkySurvey SkySurvey => SkySurveys.For(Survey);

    /// <summary>True for DSS2 colour: the only survey N.I.N.A.'s cache plates and the SkyView fallback (DSS2 red) also hold.</summary>
    public bool IsDss => SkySurvey == SkySurveys.Dss2Colour;

    private static string N(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    public string Url(string host) =>
        $"https://{host}/hips-image-services/hips2fits?hips={Uri.EscapeDataString(Survey)}&width={WidthPx}&height={HeightPx}"
        + $"&projection=TAN&coordsys=icrs&ra={N(RaDeg)}&dec={N(DecDeg)}&fov={N(FovDeg)}&rotation_angle={N(RotationDeg)}&format=jpg";

    public const string SkyViewSurvey = "DSS2 Red";

    /// <summary>The picture's width and height in degrees; FovDeg is the larger of the two, as hips2fits takes it.</summary>
    public (double Width, double Height) SizeDeg =>
        WidthPx >= HeightPx ? (FovDeg, FovDeg * HeightPx / WidthPx) : (FovDeg * WidthPx / HeightPx, FovDeg);

    /// <summary>
    /// #295: the same field from NASA SkyView (DSS2 red), the fallback when hips2fits does not answer. SkyView draws north up and
    /// east left, as every Asterly picture now is. Square-root scaling: SkyView's default (log) lifts the DSS sky to a light grey that
    /// hides the nebula; square root keeps the sky dark.
    /// </summary>
    public string SkyViewUrl()
    {
        var (width, height) = SizeDeg;
        return "https://skyview.gsfc.nasa.gov/current/cgi/runquery.pl?Survey=" + Uri.EscapeDataString(SkyViewSurvey)
            + $"&Position={N(RaDeg)},{N(DecDeg)}&Coordinates=J2000&Projection=Tan&Pixels={WidthPx},{HeightPx}&Size={N(width)},{N(height)}"
            + "&Scaling=Sqrt&Return=JPEG";
    }

    /// <summary>
    /// The file name ending of a SkyView picture. Pictures saved before square-root scaling and the stretch (<see cref="PictureStretch"/>)
    /// end otherwise and are passed over, so the washed-out ones are fetched again.
    /// </summary>
    public const string SkyViewSuffix = "-skyview-v2.jpg";

    /// <summary>A file-name-safe key for everything that changes the picture; the same key is the same cutout.</summary>
    public string CacheKey =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"v1|{Survey}|{N(RaDeg)}|{N(DecDeg)}|{N(FovDeg)}|{WidthPx}|{HeightPx}|{N(RotationDeg)}")))
            .ToLowerInvariant();
}

/// <summary>A point on the picture, as fractions of its width and height (0 at the left and top).</summary>
public readonly record struct FramePoint(double X, double Y);

/// <summary>
/// The sky behind a single-frame picture (#58): WidthDeg x HeightDeg centred on the target and turned so that a long side
/// at LongSideDeg (north through east) is horizontal, as hips2fits draws it. It maps an offset from the target (east and
/// north, arcminutes) to a point on the picture and back, and gives the outline of a frame placed by hand, so the frame
/// can move and turn on the picture without fetching another one. Small fields are taken as flat, as the cutout's TAN
/// projection draws them.
/// </summary>
public sealed record PictureSky(double WidthDeg, double HeightDeg, double LongSideDeg, double FrameLongDeg, double FrameShortDeg)
{
    private const double Degrees = Math.PI / 180.0;

    // On the screen (x right, y down) north points along (-cos P, -sin P) and east along (-sin P, cos P) for a picture turned
    // by 90 - P: the directions the compass of SurveyImageView draws.
    private (double X, double Y) North => (-Math.Cos(LongSideDeg * Degrees), -Math.Sin(LongSideDeg * Degrees));

    private (double X, double Y) East => (-Math.Sin(LongSideDeg * Degrees), Math.Cos(LongSideDeg * Degrees));

    /// <summary>Where a sky direction (position angle, north through east) points on the screen, one degree long.</summary>
    private (double X, double Y) Along(double positionAngleDeg)
    {
        double c = Math.Cos(positionAngleDeg * Degrees), s = Math.Sin(positionAngleDeg * Degrees);
        return (c * North.X + s * East.X, c * North.Y + s * East.Y);
    }

    public FramePoint ToPicture(double eastArcmin, double northArcmin)
    {
        double e = eastArcmin / 60.0, n = northArcmin / 60.0;
        return new FramePoint(0.5 + (e * East.X + n * North.X) / WidthDeg, 0.5 + (e * East.Y + n * North.Y) / HeightDeg);
    }

    public (double EastArcmin, double NorthArcmin) ToOffset(FramePoint point)
    {
        double x = (point.X - 0.5) * WidthDeg, y = (point.Y - 0.5) * HeightDeg;
        return ((x * East.X + y * East.Y) * 60.0, (x * North.X + y * North.Y) * 60.0);
    }

    /// <summary>The four corners of the frame at the placement. NINA's camera angle is a quarter turn on from the long side.</summary>
    public IReadOnlyList<FramePoint> Outline(FramePlacement placement)
    {
        var centre = ToPicture(placement.OffsetEastArcmin, placement.OffsetNorthArcmin);
        var (lx, ly) = Along(placement.CameraAngleDeg - 90.0);
        var (sx, sy) = Along(placement.CameraAngleDeg);
        double l = FrameLongDeg / 2, w = FrameShortDeg / 2;
        return new[] { (1, 1), (1, -1), (-1, -1), (-1, 1) }
            .Select(c => new FramePoint(
                centre.X + (c.Item1 * l * lx + c.Item2 * w * sx) / WidthDeg,
                centre.Y + (c.Item1 * l * ly + c.Item2 * w * sy) / HeightDeg))
            .ToList();
    }
}

/// <summary>
/// The target on the picture (#295): its centre as fractions, its size in degrees, and how far its major axis is turned from the
/// picture's horizontal (degrees, counter-clockwise on the screen). PictureWidthDeg gives the scale, so it can be drawn with or
/// without the survey image under it.
/// </summary>
public sealed record PictureTarget(FramePoint Centre, double MajorDeg, double MinorDeg, double TiltDeg, double PictureWidthDeg)
{
    public static PictureTarget? On(Target target, double widthDeg, double heightDeg, double longSideDeg, double centreRaHours, double centreDecDeg,
        double? defaultAngleDeg = null)
    {
        if (target.MajorAxisArcmin is not > 0 || widthDeg <= 0 || heightDeg <= 0)
            return null;

        var major = target.MajorAxisArcmin.Value;
        var minor = target.MinorAxisArcmin is > 0 ? target.MinorAxisArcmin.Value : major;
        var hours = ((target.RaHours - centreRaHours) % 24.0 + 36.0) % 24.0 - 12.0;
        var east = hours * 15.0 * Math.Cos(centreDecDeg * Math.PI / 180.0) * 60.0;
        var north = (target.DecDeg - centreDecDeg) * 60.0;
        var centre = new PictureSky(widthDeg, heightDeg, longSideDeg, 0, 0).ToPicture(east, north);
        // Without a catalogue angle the major axis is taken along the long side, as the computed framing does.
        var tilt = (target.PositionAngleDeg ?? defaultAngleDeg ?? longSideDeg) - longSideDeg;
        return new PictureTarget(centre, major / 60.0, minor / 60.0, tilt, widthDeg);
    }
}

/// <summary>
/// What to fetch and draw for a pick: the cutout request, the panel outlines for a mosaic, and the words that go with the
/// picture. Unavailable says why there is no cutout (and then Request is null). A single frame has Sky, to draw the frame
/// where it is placed (#58). The picture is north up and east left, as NINA's Framing Assistant shows it (#295); the frame and
/// the panels are turned on it by their angle, so a changed camera angle turns the outline, not the sky.
/// </summary>
public sealed record CutoutPlan(CutoutRequest? Request, IReadOnlyList<IReadOnlyList<FramePoint>> Frames, string Caption, string? Unavailable,
    PictureSky? Sky = null, PictureTarget? Target = null)
{
    /// <summary>
    /// #326: why the chosen survey has no picture of this field (Pan-STARRS south of -30 degrees), or null. The frame is still
    /// drawn on the plain sky; only the download is not asked for.
    /// </summary>
    public string? OutOfSurvey => Request is { } request && !request.SkySurvey.Covers(request.DecDeg)
        ? $"{request.SkySurvey.Name} does not cover declination {request.DecDeg.ToString("0", CultureInfo.InvariantCulture)} degrees "
          + $"(it reaches {request.SkySurvey.MinDecDeg.ToString("0", CultureInfo.InvariantCulture)}). Choose another survey."
        : null;

    private const int LongSidePixels = 1800;

    /// <summary>A long side along east-west: a picture "turned" to it is north up.</summary>
    public const double NorthUp = 90.0;

    /// <summary>A single frame's picture is this many times the Rig's field, so the frame can be moved and turned on it.</summary>
    public const double SingleFrameScale = 2.0;

    /// <summary>Room around a mosaic's turned grid, as a share of its extent.</summary>
    public const double MosaicMargin = 1.15;

    public static readonly string Credit = SkySurveys.Dss2Colour.Credit;

    public const string SkyViewCredit =
        "Digitized Sky Survey (DSS2 red), STScI/NASA. Image via SkyView, NASA Goddard Space Flight Center.";

    private static CutoutPlan None(string reason) => new(null, Array.Empty<IReadOnlyList<FramePoint>>(), "", reason);

    public static CutoutPlan For(PlanResult result, Pick pick, SkySurvey? survey = null)
    {
        survey ??= SkySurveys.Dss2Colour;
        if (pick.Target.Kind == TargetKind.Moon)
            return None("No survey image for the Moon: it moves across the sky.");
        if (result.Rig is not { } rig)
            return None("No survey image: it needs a Rig for the field of view.");

        var (width, height) = FieldOfView.For(rig);
        double longSide = Math.Max(width, height), shortSide = Math.Min(width, height);
        var angle = FrameAim.ComputedLongSideDeg(pick);

        if (pick.Mosaic is { } mosaic)
            return ForMosaic(mosaic, pick.Target, survey);

        var request = SingleFrameRequest(rig, pick.Target, survey);
        var (pictureWidth, pictureHeight) = request.SizeDeg;
        var sky = new PictureSky(pictureWidth, pictureHeight, NorthUp, longSide, shortSide);
        string D(double degrees) => degrees.ToString("0.00", CultureInfo.InvariantCulture);
        return new CutoutPlan(
            request,
            Array.Empty<IReadOnlyList<FramePoint>>(),
            $"Survey image: {survey.Name}, {D(sky.WidthDeg)} x {D(sky.HeightDeg)} degrees around the {D(longSide)} x {D(shortSide)} degree frame, north up. "
            + "The outline is the frame.",
            null,
            sky,
            PictureTarget.On(pick.Target, sky.WidthDeg, sky.HeightDeg, NorthUp, pick.Target.RaHours, pick.Target.DecDeg, angle));
    }

    /// <summary>
    /// The picture of a single frame: centred on the target and north up whatever the placement, so moving or turning the frame
    /// fetches nothing. Twice the long side across and twice the short side down hold the frame at any angle (its diagonal is
    /// shorter than either). The shortlist prefetch asks for exactly this request, so the picture is already there.
    /// </summary>
    public static CutoutRequest SingleFrameRequest(Rig rig, Target target, SkySurvey? survey = null)
    {
        var (width, height) = FieldOfView.For(rig);
        double longSide = Math.Max(width, height), shortSide = Math.Min(width, height);
        var heightPx = (int)Math.Round(LongSidePixels * shortSide / longSide);
        return new CutoutRequest(target.RaHours * 15.0, target.DecDeg, SingleFrameScale * longSide, LongSidePixels, heightPx, 0,
            (survey ?? SkySurveys.Dss2Colour).Id);
    }

    /// <summary>The picture for a mosaic: the kept one, or a draft being set (#306), centred on the grid and big enough to hold it.</summary>
    public static CutoutPlan ForMosaic(MosaicPlan mosaic, Target target, SkySurvey? survey = null)
    {
        survey ??= SkySurveys.Dss2Colour;
        // A north-up picture big enough for the turned grid, with room around it.
        var corners = GridCorners(mosaic).SelectMany(p => p).ToList();
        var pictureW = 2 * corners.Max(c => Math.Abs(c.EastArcmin)) / 60.0 * MosaicMargin;
        var pictureH = 2 * corners.Max(c => Math.Abs(c.NorthArcmin)) / 60.0 * MosaicMargin;
        var widthPx = pictureW >= pictureH ? LongSidePixels : (int)Math.Round(LongSidePixels * pictureW / pictureH);
        var heightPx = pictureW >= pictureH ? (int)Math.Round(LongSidePixels * pictureH / pictureW) : LongSidePixels;
        var request = new CutoutRequest(mosaic.CenterRaHours * 15.0, mosaic.CenterDecDeg, Math.Max(pictureW, pictureH), widthPx, heightPx, 0, survey.Id);
        var (width, height) = request.SizeDeg;

        return new CutoutPlan(
            request,
            Outlines(mosaic, request),
            MosaicCaption(mosaic, survey),
            null,
            Target: PictureTarget.On(target, width, height, NorthUp, mosaic.CenterRaHours, mosaic.CenterDecDeg, mosaic.PositionAngleDeg));
    }

    /// <summary>The words above a mosaic's picture; the angle is the camera angle, the number in the field (#306, #340).</summary>
    public static string MosaicCaption(MosaicPlan mosaic, SkySurvey? survey = null) =>
        $"Survey image: {(survey ?? SkySurveys.Dss2Colour).Name}, {mosaic.Columns} x {mosaic.Rows} mosaic ({mosaic.Panels.Count} panels), north up, "
        + $"camera angle {FramingRules.CameraAngleDeg(mosaic.PositionAngleDeg).ToString("0", CultureInfo.InvariantCulture)} degrees. "
        + "Outlines are the panels.";

    /// <summary>True when every corner lies on the picture, so a draft needs no other picture (#306).</summary>
    public static bool Holds(IReadOnlyList<IReadOnlyList<FramePoint>> frames) =>
        frames.SelectMany(f => f).All(c => c.X is >= 0 and <= 1 && c.Y is >= 0 and <= 1);

    /// <summary>The sky under a point of a north-up picture: right ascension in hours and declination in degrees (#306).</summary>
    public static (double RaHours, double DecDeg) SkyAt(CutoutRequest request, FramePoint point)
    {
        var (width, height) = request.SizeDeg;
        var (east, north) = new PictureSky(width, height, NorthUp, 0, 0).ToOffset(point);
        var dec = Math.Clamp(request.DecDeg + north / 60.0, -90.0, 90.0);
        var ra = request.RaDeg / 15.0 + east / 60.0 / Math.Max(Math.Cos(request.DecDeg * Math.PI / 180.0), 1e-6) / 15.0;
        return (((ra % 24.0) + 24.0) % 24.0, dec);
    }

    /// <summary>
    /// A mosaic's panel outlines on a picture already fetched (#303): a draft drawn while it is being set, without fetching another
    /// picture. Panels off the picture are cut at its edge.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<FramePoint>> Outlines(MosaicPlan mosaic, CutoutRequest request)
    {
        var (width, height) = request.SizeDeg;
        var picture = new PictureSky(width, height, NorthUp, 0, 0);
        // Where the grid's centre is from the picture's, on the sky (arcminutes, east and north).
        var hours = ((mosaic.CenterRaHours - request.RaDeg / 15.0) % 24.0 + 36.0) % 24.0 - 12.0;
        var shiftEast = hours * 15.0 * Math.Cos(request.DecDeg * Math.PI / 180.0) * 60.0;
        var shiftNorth = (mosaic.CenterDecDeg - request.DecDeg) * 60.0;
        return GridCorners(mosaic)
            .Select(p => (IReadOnlyList<FramePoint>)p.Select(c => picture.ToPicture(c.EastArcmin + shiftEast, c.NorthArcmin + shiftNorth)).ToList())
            .ToList();
    }

    /// <summary>Each panel's four corners as offsets on the sky from the grid's centre (arcminutes, east and north), in panel order.</summary>
    private static List<List<(double EastArcmin, double NorthArcmin)>> GridCorners(MosaicPlan mosaic)
    {
        // The grid in its own frame: columns along the long side at the mosaic's angle, rows across it, as fractions of the grid.
        double stepW = mosaic.PanelWidthDeg * (1 - mosaic.OverlapFraction), stepH = mosaic.PanelHeightDeg * (1 - mosaic.OverlapFraction);
        var totalW = mosaic.PanelWidthDeg + (mosaic.Columns - 1) * stepW;
        var totalH = mosaic.PanelHeightDeg + (mosaic.Rows - 1) * stepH;
        var grid = new PictureSky(totalW, totalH, mosaic.PositionAngleDeg, 0, 0);
        return mosaic.Panels.Select(panel =>
        {
            var centreX = (panel.Column - (mosaic.Columns - 1) / 2.0) * stepW;
            var centreY = (panel.Row - (mosaic.Rows - 1) / 2.0) * stepH;
            return new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
                .Select(c => grid.ToOffset(new FramePoint(
                    (centreX + c.Item1 * mosaic.PanelWidthDeg / 2 + totalW / 2) / totalW,
                    (centreY + c.Item2 * mosaic.PanelHeightDeg / 2 + totalH / 2) / totalH)))
                .ToList();
        }).ToList();
    }
}

/// <summary>
/// The picture's file, or why there is none, the credit of the service that drew it, and its status (#333). A source that does not
/// set the status gets one derived from the problem, so every result carries a status.
/// </summary>
public sealed record CutoutResult(string? Path, string? Problem, string? Credit = null, PictureStatus? Given = null)
{
    public PictureStatus Status => Given
        ?? (Path is null
            ? PictureStatus.Failed(PictureFailure.Other, detail: Problem)
            : PictureStatus.Online("DSS2 colour (CDS)", CutoutRequest.PrimaryHost));
}

public interface ICutoutSource
{
    Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>#334: the same, reporting the share (0 to 1) of a download received when its size is known. A source that cannot tell reports nothing.</summary>
    Task<CutoutResult> GetAsync(CutoutRequest request, IProgress<double>? progress, CancellationToken cancellationToken = default) =>
        GetAsync(request, cancellationToken);

    /// <summary>True when the picture is already on disk, so asking for it costs the service nothing.</summary>
    bool IsCached(CutoutRequest request) => false;
}

/// <summary>
/// Fetches cutouts from CDS hips2fits one at a time, on request only, and keeps each in a local cache so it is asked for
/// once. When neither CDS host answers, NASA SkyView draws the same field (#295). Failures come back as a written problem,
/// never as an exception. The survey is static, so a cached picture is kept for good.
/// </summary>
public sealed class HttpCutoutSource : ICutoutSource
{
    public const int MaxBytes = 8 * 1024 * 1024;
    public const string SkyViewHost = "skyview.gsfc.nasa.gov";

    /// <summary>A CDS host that does not answer in this time is passed over, so the fallback comes in seconds, not minutes.</summary>
    public static readonly TimeSpan CdsTimeout = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan SkyViewTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly string _cacheFolder;
    private readonly string _userAgent;
    private readonly TimeSpan _cdsTimeout;
    private readonly TimeSpan _skyViewTimeout;

    public HttpCutoutSource(HttpClient http, string cacheFolder, string userAgent, TimeSpan? cdsTimeout = null, TimeSpan? skyViewTimeout = null)
    {
        _http = http;
        _cacheFolder = cacheFolder;
        _userAgent = userAgent;
        _cdsTimeout = cdsTimeout ?? CdsTimeout;
        _skyViewTimeout = skyViewTimeout ?? SkyViewTimeout;
    }

    public static string DefaultCacheFolder() =>
        Path.Combine(AppFolders.LocalData(), "cutouts");

    public bool IsCached(CutoutRequest request) =>
        File.Exists(Path.Combine(_cacheFolder, request.CacheKey + ".jpg"))
        || (request.IsDss && File.Exists(Path.Combine(_cacheFolder, request.CacheKey + CutoutRequest.SkyViewSuffix)));

    public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) => GetAsync(request, null, cancellationToken);

    public async Task<CutoutResult> GetAsync(CutoutRequest request, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        var cdsPath = Path.Combine(_cacheFolder, request.CacheKey + ".jpg");
        var skyViewPath = Path.Combine(_cacheFolder, request.CacheKey + CutoutRequest.SkyViewSuffix);
        var survey = request.SkySurvey;
        if (File.Exists(cdsPath))
            return new CutoutResult(cdsPath, null, survey.Credit,
                PictureStatus.Saved(true, CutoutRequest.PrimaryHost, File.GetLastWriteTime(cdsPath)));
        if (request.IsDss && File.Exists(skyViewPath))
            return new CutoutResult(skyViewPath, null, CutoutPlan.SkyViewCredit,
                PictureStatus.Saved(true, SkyViewHost, File.GetLastWriteTime(skyViewPath)));

        string? problem = null;
        var failure = PictureFailure.Other;
        string? lastHost = null;
        // SkyView holds DSS2 red, so it stands in only for DSS2 colour; the other surveys have both CDS hosts (#326).
        var sources = new[]
        {
            (Url: request.Url(CutoutRequest.PrimaryHost), Path: cdsPath, Credit: survey.Credit, Timeout: _cdsTimeout, Host: CutoutRequest.PrimaryHost, Survey: $"{survey.Name} (CDS)"),
            (Url: request.Url(CutoutRequest.MirrorHost), Path: cdsPath, Credit: survey.Credit, Timeout: _cdsTimeout, Host: CutoutRequest.MirrorHost, Survey: $"{survey.Name} (CDS)"),
            (Url: request.SkyViewUrl(), Path: skyViewPath, Credit: CutoutPlan.SkyViewCredit, Timeout: _skyViewTimeout, Host: SkyViewHost, Survey: "DSS2 red (SkyView)"),
        }.Where(s => request.IsDss || s.Host != SkyViewHost);
        foreach (var source in sources)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(source.Timeout);
            lastHost = source.Host;
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, source.Url);
                message.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
                using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                if (!response.IsSuccessStatusCode)
                {
                    problem = $"The survey service answered {(int)response.StatusCode} ({response.ReasonPhrase ?? ((HttpStatusCode)response.StatusCode).ToString()}).";
                    failure = PictureFailure.Refused;
                    continue;
                }

                if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                {
                    problem = "The survey service did not return an image.";
                    failure = PictureFailure.Refused;
                    continue;
                }

                if (response.Content.Headers.ContentLength > MaxBytes)
                    return new CutoutResult(null, "The survey image is larger than 8 MB; not used.");

                var bytes = await ReadAsync(response.Content, progress, timeout.Token);
                if (bytes is null || bytes.Length > MaxBytes)
                    return new CutoutResult(null, "The survey image is larger than 8 MB; not used.");

                // SkyView's greyscale picture keeps a light sky over a wide field even with square-root scaling; it is darkened here.
                if (source.Host == SkyViewHost)
                    bytes = PictureStretch.Darken(bytes);

                Directory.CreateDirectory(_cacheFolder);
                var temp = source.Path + ".part";
                await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                File.Move(temp, source.Path, overwrite: true);
                return new CutoutResult(source.Path, null, source.Credit, PictureStatus.Online(source.Survey, source.Host, DateTimeOffset.Now));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                problem = $"The survey service did not answer within {source.Timeout.TotalSeconds:0} s.";
                failure = PictureFailure.Timeout;
            }
            catch (HttpRequestException ex)
            {
                problem = $"The survey service could not be reached: {ex.Message}.";
                failure = ex.InnerException is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused }
                    ? PictureFailure.Refused
                    : PictureFailure.NoNetwork;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new CutoutResult(null, $"The survey image could not be saved: {ex.Message}.");
            }
        }

        return new CutoutResult(null, problem, null, PictureStatus.Failed(failure, lastHost, DateTimeOffset.Now, problem));
    }

    /// <summary>
    /// Reads the body in pieces, reporting the share received when the server gave its length (#334); null once it passes
    /// <see cref="MaxBytes"/>, so a server that sent no length cannot fill the memory either.
    /// </summary>
    private static async Task<byte[]?> ReadAsync(HttpContent content, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var length = content.Headers.ContentLength is long n && n > 0 ? n : (long?)null;
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var body = new MemoryStream(length is { } size ? (int)Math.Min(size, MaxBytes) : 64 * 1024);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            body.Write(buffer, 0, read);
            if (body.Length > MaxBytes)
                return null;
            if (length is { } total)
                progress?.Report(Math.Min(1.0, (double)body.Length / total));
        }

        return body.ToArray();
    }
}
