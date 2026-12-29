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
    string default_language);

sealed record HealthResponse(
    string status,
    bool face_model_present,
    bool plate_model_present);

static class AppEndpoints
{
    public static void MapInterface(this WebApplication app, string root, Settings settings, long limit)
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

        app.MapGet("/config", () => new ConfigResponse(
            settings.MaxResolution,
            settings.FaceConfidence,
            settings.PlateConfidence,
            limit,
            settings.Faces,
            settings.Plates,
            settings.AutoProcess,
            settings.AutoDownload,
            settings.DefaultLanguage));

        var licenses = new Lazy<Dictionary<string, string>>(() => ReadLicenses(root));
        app.MapGet("/licenses", () => licenses.Value);

        app.MapGet("/health", () => new HealthResponse("ok", true, true));
    }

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

    static IResult ErrorResult(string detail, int statusCode) =>
        Results.Text(
            JsonSerializer.Serialize(new ErrorResponse(detail), AppJsonContext.Default.ErrorResponse),
            "application/json",
            statusCode: statusCode);

    public static void MapBlur(this WebApplication app, Settings settings, long limit, Detectors detectors, SemaphoreSlim gate)
    {
        app.MapPost("/blur", async (
            HttpContext context,
            IFormFile file,
            [FromQuery] string mode = "blur",
            [FromQuery] float? face_confidence = null,
            [FromQuery] bool faces = true,
            [FromQuery] bool plates = false,
            [FromQuery] int? max_resolution = null,
            [FromQuery] float? plate_confidence = null) =>
        {
            var faceConfidence = face_confidence ?? settings.FaceConfidence;
            var plateConfidence = plate_confidence ?? settings.PlateConfidence;
            var resolution = max_resolution ?? settings.MaxResolution;

            if ((!faces && !plates)
                || mode is not ("blur" or "pixelate" or "solid")
                || !(faceConfidence is >= .1f and <= 1f)
                || !(plateConfidence is >= .1f and <= 1f)
                || resolution is < 0 or > 8192)
            {
                return ErrorResult("Invalid detection options", 422);
            }

            if (file.Length > limit)
            {
                return ErrorResult("Upload too large", 413);
            }

            AppLog.Debug(
                $"Blur request: file={file.FileName}, bytes={file.Length}, mode={mode}, faces={faces}, plates={plates}, " +
                $"maxResolution={resolution}, faceConfidence={faceConfidence}, plateConfidence={plateConfidence}");

            await gate.WaitAsync(context.RequestAborted);

            try
            {
                using var stream = file.OpenReadStream();
                var result = ImageProcessing.Process(
                    stream,
                    detectors,
                    new ProcessOptions(faces, plates, faceConfidence, plateConfidence, resolution, mode),
                    file.FileName);

                context.Response.Headers["X-Faces-Detected"] = result.Faces.ToString();
                context.Response.Headers["X-Plates-Detected"] = result.Plates.ToString();
                context.Response.Headers["X-Output-Width"] = result.Width.ToString();
                context.Response.Headers["X-Output-Height"] = result.Height.ToString();
                context.Response.Headers["Cache-Control"] = "no-store";

                return Results.File(result.Png, "image/png");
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
            finally
            {
                gate.Release();
            }
        }).DisableAntiforgery();
    }
}
