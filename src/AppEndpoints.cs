using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

sealed record ConfigResponse(
    int max_resolution,
    float face_confidence,
    float plate_confidence,
    long max_upload_bytes,
    bool faces,
    bool plates,
    bool auto_process,
    bool auto_download,
    string default_language,
    int max_parallel_jobs,
    bool can_save_defaults,
    bool enable_output_format_selection,
    string output_format);

sealed record SettingsDefaultsRequest(
    bool faces,
    bool plates,
    int max_resolution,
    float face_confidence,
    float plate_confidence,
    bool auto_process,
    bool auto_download,
    string? default_language,
    string? output_format);

sealed record HealthResponse(
    string status,
    bool face_model_present,
    bool plate_model_present);

static class AppEndpoints
{
    public static void MapInterface(this WebApplication app, string root, Settings settings, long limit, int maxParallelJobs, bool local)
    {
        foreach (var asset in new[] { "workspace.css", "docs.css", "workspace.js", "languages.js", "zip.js", "docs.js" })
        {
            var content = File.ReadAllBytes(Path.Combine(root, "web", asset));
            var type = asset.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/javascript";
            app.MapGet("/" + asset, () => Results.Bytes(content, type)).ExcludeFromDescription();
        }

        var localizations = Path.Combine(root, "web", "localizations");
        if (Directory.Exists(localizations))
        {
            foreach (var file in Directory.EnumerateFiles(localizations, "*.json").Order(StringComparer.Ordinal))
            {
                if (Path.GetFileName(file).Equals("languages.json", StringComparison.OrdinalIgnoreCase)) continue;
                var content = File.ReadAllBytes(file);
                app.MapGet("/localizations/" + Path.GetFileName(file), () => Results.Bytes(content, "application/json"))
                    .ExcludeFromDescription();
            }
        }

        app.MapGet("/localizations/languages.json", () => Results.Bytes(SupportedLanguages.Manifest, "application/json"))
            .ExcludeFromDescription();

        var html = File.ReadAllText(Path.Combine(root, "web", "index.html"));
        var logo = File.ReadAllBytes(Path.Combine(root, "web", "logo.svg"));

        app.MapGet("/", () => Results.Content(html, "text/html"))
            .ExcludeFromDescription();

        app.MapGet("/docs", () => Results.Content(
            html.Replace("<body data-view=\"app\">", "<body data-view=\"docs\">"),
            "text/html"))
            .ExcludeFromDescription();

        app.MapGet("/logo.svg", () => Results.Bytes(logo, "image/svg+xml"))
            .ExcludeFromDescription();

        app.MapGet("/config", () => BuildConfig(settings, limit, maxParallelJobs, local));

        if (local)
        {
            var path = Path.Combine(root, StartupSettings.LocalSettingsFileName);
            var saveLock = new object();
            app.MapPost("/settings/defaults", (SettingsDefaultsRequest request) =>
            {
                lock (saveLock)
                {
                    var candidate = new Settings();
                    candidate.CopyFrom(settings);
                    candidate.Faces = request.faces;
                    candidate.Plates = request.plates;
                    candidate.MaxResolution = request.max_resolution;
                    candidate.FaceConfidence = request.face_confidence;
                    candidate.PlateConfidence = request.plate_confidence;
                    candidate.AutoProcess = request.auto_process;
                    candidate.AutoDownload = request.auto_download;
                    if (!string.IsNullOrWhiteSpace(request.default_language))
                    {
                        candidate.DefaultLanguage = request.default_language;
                    }
                    if (!string.IsNullOrWhiteSpace(request.output_format))
                    {
                        if (!Settings.IsSupportedOutputFormat(request.output_format))
                        {
                            return ErrorResult("Invalid settings", 422);
                        }
                        candidate.OutputFormat = request.output_format.Trim().ToLowerInvariant();
                    }

                    return SaveLocalSettings(path, settings, candidate, limit, maxParallelJobs, local);
                }
            }).DisableAntiforgery();

            app.MapPost("/settings/defaults/reset", () =>
            {
                lock (saveLock)
                {
                    var defaults = new Settings();
                    var candidate = new Settings();
                    candidate.CopyFrom(settings);
                    candidate.Faces = defaults.Faces;
                    candidate.Plates = defaults.Plates;
                    candidate.MaxResolution = defaults.MaxResolution;
                    candidate.FaceConfidence = defaults.FaceConfidence;
                    candidate.PlateConfidence = defaults.PlateConfidence;
                    candidate.AutoProcess = defaults.AutoProcess;
                    candidate.AutoDownload = defaults.AutoDownload;
                    candidate.DefaultLanguage = defaults.DefaultLanguage;
                    candidate.OutputFormat = defaults.OutputFormat;

                    return SaveLocalSettings(path, settings, candidate, limit, maxParallelJobs, local);
                }
            }).DisableAntiforgery();
        }

        var licenses = new Lazy<Dictionary<string, string>>(() => ReadLicenses(root));
        app.MapGet("/licenses", () => licenses.Value);

        app.MapGet("/health", () => new HealthResponse("ok", true, true));
    }

    private static IResult SaveLocalSettings(
        string path,
        Settings settings,
        Settings candidate,
        long limit,
        int maxParallelJobs,
        bool local)
    {
        try
        {
            candidate.Validate();
        }
        catch (InvalidDataException)
        {
            return ErrorResult("Invalid settings", 422);
        }

        try
        {
            StartupSettings.SaveSettings(path, candidate);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Cannot save local settings", exception);
            return ErrorResult("Cannot save settings", 500);
        }

        settings.CopyFrom(candidate);
        return Results.Json(
            BuildConfig(settings, limit, maxParallelJobs, local),
            AppJsonContext.Default.ConfigResponse);
    }

    private static ConfigResponse BuildConfig(Settings settings, long limit, int maxParallelJobs, bool local) =>
        new(
            settings.MaxResolution,
            settings.FaceConfidence,
            settings.PlateConfidence,
            limit,
            settings.Faces,
            settings.Plates,
            settings.AutoProcess,
            settings.AutoDownload,
            settings.DefaultLanguage,
            maxParallelJobs,
            local,
            settings.EnableOutputFormatSelection,
            settings.OutputFormat);

    private static Dictionary<string, string> ReadLicenses(string root)
    {
        var documents = new Dictionary<string, string>();
        foreach (var name in new[] { "LICENSE", "THIRD-PARTY.md" })
        {
            var path = Path.Combine(root, name);
            if (File.Exists(path)) documents[name] = File.ReadAllText(path);
        }

        var folder = Path.Combine(root, "licenses");
        if (!Directory.Exists(folder)) return documents;

        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var path in Directory.EnumerateFiles(folder, "*", options).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("NOTICE", StringComparison.OrdinalIgnoreCase)) continue;

            documents[Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(path);
        }
        return documents;
    }

    internal static string MasksHeader(ProcessResult result) =>
        string.Join(';', result.Masks.Take(500).Select(mask => $"{mask.X},{mask.Y},{mask.W},{mask.H}"));

    internal static IResult ErrorResult(string detail, int statusCode) =>
        Results.Text(
            JsonSerializer.Serialize(new ErrorResponse(detail), AppJsonContext.Default.ErrorResponse),
            "application/json",
            statusCode: statusCode);

    internal static bool TryBuildOptions(
        Settings settings,
        string mode,
        float? face_confidence,
        bool faces,
        bool plates,
        int? max_resolution,
        float? plate_confidence,
        string? output_format,
        out ProcessOptions options)
    {
        if (string.IsNullOrEmpty(mode)) mode = "blur";
        var faceConfidence = face_confidence ?? settings.FaceConfidence;
        var plateConfidence = plate_confidence ?? settings.PlateConfidence;
        var resolution = max_resolution ?? settings.MaxResolution;
        var format = settings.EnableOutputFormatSelection && output_format is not null
            ? output_format
            : settings.OutputFormat;
        format = format?.Trim().ToLowerInvariant() ?? "png";
        options = new ProcessOptions(faces, plates, faceConfidence, plateConfidence, resolution, mode, format);

        return (faces || plates)
            && mode is "blur" or "pixelate" or "solid"
            && ImageProcessing.IsValidOutputFormat(format)
            && faceConfidence is >= .1f and <= 1f
            && plateConfidence is >= .1f and <= 1f
            && resolution is >= 0 and <= 8192;
    }

    public static void MapBlur(this WebApplication app, Settings settings, long limit, ProcessingHub hub)
    {
        app.MapPost("/blur", async (
            HttpContext context,
            IFormFile file,
            [FromQuery] string mode = "blur",
            [FromQuery] float? face_confidence = null,
            [FromQuery] bool faces = true,
            [FromQuery] bool plates = false,
            [FromQuery] int? max_resolution = null,
            [FromQuery] float? plate_confidence = null,
            [FromQuery] string? output_format = null) =>
        {
            if (!TryBuildOptions(
                    settings, mode, face_confidence, faces, plates, max_resolution, plate_confidence, output_format, out var options))
            {
                return ErrorResult("Invalid detection options", 422);
            }

            // The request body may be larger to support batch uploads on /jobs;
            // /blur still enforces the per-image limit.
            if (file.Length > limit || context.Request.ContentLength > limit + 65536)
            {
                return ErrorResult("Upload too large", 413);
            }

            AppLog.Debug(
                $"Blur request: file={file.FileName}, bytes={file.Length}, mode={mode}, faces={faces}, plates={plates}, " +
                $"maxResolution={options.MaxResolution}, faceConfidence={options.FaceConfidence}, " +
                $"plateConfidence={options.PlateConfidence}");

            try
            {
                using var stream = file.OpenReadStream();
                var result = await hub.ProcessAsync(stream, options, file.FileName, context.RequestAborted);

                context.Response.Headers["X-Faces-Detected"] = result.Faces.ToString();
                context.Response.Headers["X-Plates-Detected"] = result.Plates.ToString();
                context.Response.Headers["X-Output-Width"] = result.Width.ToString();
                context.Response.Headers["X-Output-Height"] = result.Height.ToString();
                context.Response.Headers["X-Masks"] = MasksHeader(result);
                context.Response.Headers["Cache-Control"] = "no-store";

                return Results.File(result.Output, ImageProcessing.OutputContentType(result.OutputFormat));
            }
            catch (InvalidDataException exception)
            {
                AppLog.Error("Invalid image or model output", exception);
                return ErrorResult("Invalid image or model output", 400);
            }
            catch (Exception exception)
            {
                AppLog.Error("Processing failed", exception);
                return ErrorResult("Image processing failed", 503);
            }
        }).DisableAntiforgery();
    }
}
