using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;
using SkiaSharp;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

var root = AppContext.BaseDirectory;
var settingsPath = Path.Combine(root, "settings.json");
var json = new JsonSerializerOptions { WriteIndented = true };
var settings = File.Exists(settingsPath)
    ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsPath), json)
        ?? throw new InvalidDataException("Invalid settings")
    : new Settings();

if (!File.Exists(settingsPath))
{
    if (!args.Contains("--skip"))
    {
        if (Console.IsInputRedirected)
        {
            throw new InvalidOperationException("Use --skip for unattended first launch.");
        }

        Console.WriteLine("ImageAnonymizer - First-time setup (Enter accepts defaults)");
        settings.Address = Ask("Server address", settings.Address, x => System.Net.IPAddress.TryParse(x, out _));
        settings.Port = int.Parse(Ask("Server port", "5088", x => int.TryParse(x, out var n) && n is >= 1 and <= 65535));
        settings.MaxResolution = int.Parse(Ask("Maximum output resolution (0 = original)", "1440", x => int.TryParse(x, out var n) && n is >= 0 and <= 8192));
        settings.MaxUploadMiB = int.Parse(Ask("Maximum upload MiB", "15", x => int.TryParse(x, out var n) && n is >= 1 and <= 100));
        settings.FaceConfidence = float.Parse(Ask("Face confidence", "0.7", ValidConfidence), CultureInfo.InvariantCulture);
        settings.PlateConfidence = float.Parse(Ask("Plate confidence", "0.5", ValidPlateConfidence), CultureInfo.InvariantCulture);
        settings.Faces = Ask("Enable faces (y/n)", "y", x => x is "y" or "n") == "y";
        settings.Plates = Ask("Enable plates (y/n)", "y", x => x is "y" or "n") == "y";
    }

    settings.Validate();
    File.WriteAllText(settingsPath + ".tmp", JsonSerializer.Serialize(settings, json));
    File.Move(settingsPath + ".tmp", settingsPath, true);
}

settings.Validate();

var modelsConfigPath = Path.Combine(root, "models.json");
if (!File.Exists(modelsConfigPath))
{
    throw new InvalidDataException("Missing models.json");
}

var modelsConfig = JsonSerializer.Deserialize<ModelsConfig>(File.ReadAllText(modelsConfigPath), json)
    ?? throw new InvalidDataException("Invalid models.json");
modelsConfig.Validate();

var models = Path.Combine(root, "models");
Directory.CreateDirectory(models);

using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(modelsConfig.DownloadTimeoutMinutes) };
await Download(modelsConfig.Face);
await Download(modelsConfig.Plate);

using var detectors = new Detectors(models, modelsConfig.Face.File, modelsConfig.Plate.File);
var builder = WebApplication.CreateBuilder(args.Where(x => x != "--skip").ToArray());
var host = settings.Address.Contains(':') ? $"[{settings.Address}]" : settings.Address;
builder.WebHost.UseUrls($"http://{host}:{settings.Port}");

long limit = settings.MaxUploadMiB * 1024L * 1024;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = limit + 65536);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = limit + 65536);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ImageAnonymizer",
        Version = "v1",
        Description = "Detect and mask faces and registration plates in images."
    });
    options.AddOperationFilterInstance(new ApiDocsFilter(settings));
});

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseSwagger(options => options.RouteTemplate = "openapi/{documentName}.json");
app.UseSwaggerUI(options =>
{
    options.RoutePrefix = "swagger";
    options.SwaggerEndpoint("../openapi/v1.json", "ImageAnonymizer v1");
});

app.MapGet("/openapi.json", () => Results.Redirect("./openapi/v1.json"))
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
    settings.Plates));

app.MapGet("/health", () => new HealthResponse("ok", true, true));

using var gate = new SemaphoreSlim(1);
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
        || !ValidConfidence(faceConfidence.ToString(CultureInfo.InvariantCulture))
        || !ValidPlateConfidence(plateConfidence.ToString(CultureInfo.InvariantCulture))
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

await app.RunAsync();

static bool ValidPlateConfidence(string value) =>
    float.TryParse(value, CultureInfo.InvariantCulture, out var number)
    && number is >= .1f and <= 1f;

static bool ValidConfidence(string value) =>
    float.TryParse(value, CultureInfo.InvariantCulture, out var number)
    && number is >= .1f and <= 1f;

static string Ask(string label, string fallback, Func<string, bool> isValid)
{
    while (true)
    {
        Console.Write($"{label} [{fallback}]: ");
        var value = Console.ReadLine() ?? throw new EndOfStreamException();

        if (string.IsNullOrWhiteSpace(value))
        {
            value = fallback;
        }

        if (isValid(value))
        {
            return value;
        }

        Console.WriteLine("Invalid value.");
    }
}

async Task Download(ModelSettings model)
{
    var path = Path.Combine(models, model.File);

    if (File.Exists(path))
    {
        if (model.Sha256 is not null)
        {
            using var existing = File.OpenRead(path);
            var existingHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(existing));

            if (!existingHash.Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Existing model checksum mismatch: " + model.File);
            }
        }

        return;
    }

    Console.WriteLine($"Downloading {model.File}...");
    var temporaryPath = path + ".tmp";

    using (var response = await client.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead))
    {
        response.EnsureSuccessStatusCode();

        await using var file = File.Create(temporaryPath);
        await response.Content.CopyToAsync(file);
    }

    if (model.Sha256 is not null)
    {
        using var file = File.OpenRead(temporaryPath);
        var downloadedHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(file));

        if (!downloadedHash.Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Model checksum mismatch");
        }
    }

    File.Move(temporaryPath, path, true);
}

class ModelsConfig
{
    [JsonPropertyName("download_timeout_minutes")]
    public int DownloadTimeoutMinutes { get; set; }

    [JsonPropertyName("face")]
    public ModelSettings Face { get; set; } = new();

    [JsonPropertyName("plate")]
    public ModelSettings Plate { get; set; } = new();

    public void Validate()
    {
        if (DownloadTimeoutMinutes is < 1 or > 60)
        {
            throw new InvalidDataException("Invalid download_timeout_minutes in models.json");
        }

        Face.Validate("face");
        Plate.Validate("plate");
    }
}

class ModelSettings
{
    [JsonPropertyName("file")]
    public string File { get; set; } = "";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    public void Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(File)
            || Path.GetFileName(File) != File
            || !Uri.TryCreate(Url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || Sha256 is not null && (Sha256.Length != 64 || !Sha256.All(Uri.IsHexDigit)))
        {
            throw new InvalidDataException($"Invalid {name} model settings in models.json");
        }
    }
}

class Settings
{
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5088;
    public int MaxResolution { get; set; } = 1440;
    public int MaxUploadMiB { get; set; } = 15;
    public float FaceConfidence { get; set; } = .7f;
    public float PlateConfidence { get; set; } = .5f;
    public bool Faces { get; set; } = true;
    public bool Plates { get; set; } = true;

    public void Validate()
    {
        if (!System.Net.IPAddress.TryParse(Address, out _)
            || Port is < 1 or > 65535
            || MaxResolution is < 0 or > 8192
            || MaxUploadMiB is < 1 or > 100
            || !(FaceConfidence is >= .1f and <= 1f)
            || !(PlateConfidence is >= .1f and <= 1f))
        {
            throw new InvalidDataException("Invalid settings.json");
        }
    }
}
