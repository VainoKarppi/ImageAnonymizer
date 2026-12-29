using Microsoft.AspNetCore.Mvc;
using SkiaSharp;
using System.Globalization;

static class AppEndpoints
{
    public static void MapInterface(this WebApplication app, string root, Settings settings, long limit)
    {
        foreach (var asset in new[] { "workspace.css", "docs.css", "workspace.js", "zip.js", "docs.js" })
        {
            var content = File.ReadAllBytes(Path.Combine(root, "web", asset));
            var type = asset.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/javascript";
            app.MapGet("/" + asset, () => Results.Bytes(content, type)).ExcludeFromDescription();
        }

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
            settings.Plates));

        app.MapGet("/health", () => new HealthResponse("ok", true, true));
    }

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
                return Results.Json(new { detail = "Invalid detection options" }, statusCode: 422);
            }

            if (file.Length > limit)
            {
                return Results.Json(new { detail = "Upload too large" }, statusCode: 413);
            }

            await gate.WaitAsync(context.RequestAborted);

            try
            {
                using var stream = file.OpenReadStream();
                using var codec = SKCodec.Create(stream);

                if (codec is null
                    || (long)codec.Info.Width * codec.Info.Height > 24000000
                    || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
                {
                    return Results.BadRequest(new { detail = "Unsupported image or exceeds 24 megapixels" });
                }

                using var image = ImageOps.Decode(codec);
                List<Box> faceBoxes = faces ? detectors.Faces(image, faceConfidence) : [];
                // The API uses a 0.1–1 plate scale; the plate model threshold is 10× lower.
                List<Box> plateBoxes = plates ? detectors.Plates(image, plateConfidence / 10f) : [];

                foreach (var box in faceBoxes)
                {
                    Detectors.Mask(image, box, .25f, mode);
                }

                foreach (var box in plateBoxes)
                {
                    Detectors.Mask(image, box, .15f, mode);
                }

                double scale = resolution == 0
                    ? 1
                    : Math.Min(
                        1,
                        Math.Min(
                            resolution / (double)Math.Min(image.Width, image.Height),
                            Math.Round(resolution * 16 / 9.0) / Math.Max(image.Width, image.Height)));
                var outputWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
                var outputHeight = Math.Max(1, (int)Math.Round(image.Height * scale));

                using var clean = ImageOps.Resize(image, outputWidth, outputHeight);
                using var output = clean.Encode(SKEncodedImageFormat.Png, 100)
                    ?? throw new InvalidDataException("PNG encoding failed");

                context.Response.Headers["X-Faces-Detected"] = faceBoxes.Count.ToString();
                context.Response.Headers["X-Plates-Detected"] = plateBoxes.Count.ToString();
                context.Response.Headers["X-Output-Width"] = clean.Width.ToString();
                context.Response.Headers["X-Output-Height"] = clean.Height.ToString();
                context.Response.Headers.CacheControl = "no-store";

                return Results.File(output.ToArray(), "image/png");
            }
            catch (InvalidDataException)
            {
                return Results.BadRequest(new { detail = "Invalid image or model output" });
            }
            catch (Exception exception)
            {
                app.Logger.LogError(exception, "Processing failed");
                return Results.Json(new { detail = "Image processing failed" }, statusCode: 503);
            }
            finally
            {
                gate.Release();
            }
        }).DisableAntiforgery();
    }
}
