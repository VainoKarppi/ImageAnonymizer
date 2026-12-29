using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;
using Photino.NET;
using SkiaSharp;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

var root = AppContext.BaseDirectory;
var settingsPath = Path.Combine(root, "settings.json");

LaunchMode? requestedMode = null;
foreach (var arg in args)
{
    requestedMode = arg switch
    {
        "--server" => LaunchMode.Api,
        "--web" => LaunchMode.Web,
        "--gui" => LaunchMode.Gui,
        _ => requestedMode
    };
}

var skipSetup = args.Contains("--skip");
// --skip without an explicit mode keeps the unattended headless behavior.
var launchMode = requestedMode ?? (skipSetup ? LaunchMode.Api : LaunchMode.Gui);
var json = new JsonSerializerOptions { WriteIndented = true };
var settings = File.Exists(settingsPath)
    ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsPath), json)
        ?? throw new InvalidDataException("Invalid settings")
    : new Settings();

if (!File.Exists(settingsPath))
{
    if (!skipSetup)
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
        settings.Https = Ask("Enable HTTPS (y/n)", "n", x => x is "y" or "n") == "y";

        if (settings.Https)
        {
            var certificate = Ask("HTTPS certificate path (PFX/PEM, empty for development certificate)", "", _ => true);
            settings.CertificatePath = string.IsNullOrWhiteSpace(certificate) ? null : certificate;
            if (settings.CertificatePath is not null)
            {
                var key = Ask("HTTPS certificate key path (optional, for separate PEM key)", "", _ => true);
                settings.CertificateKeyPath = string.IsNullOrWhiteSpace(key) ? null : key;
                var password = Ask("HTTPS certificate password (optional)", "", _ => true);
                settings.CertificatePassword = string.IsNullOrEmpty(password) ? null : password;
            }
        }
    }

    settings.Validate();
    File.WriteAllText(settingsPath + ".tmp", JsonSerializer.Serialize(settings, json));
    File.Move(settingsPath + ".tmp", settingsPath, true);
}

settings.Validate();

var certificatePath = settings.Https ? ResolveOptionalPath(root, settings.CertificatePath) : null;
var certificateKeyPath = settings.Https ? ResolveOptionalPath(root, settings.CertificateKeyPath) : null;

if (certificatePath is not null && !File.Exists(certificatePath))
{
    throw new InvalidDataException("HTTPS certificate file not found: " + certificatePath);
}

if (certificateKeyPath is not null && !File.Exists(certificateKeyPath))
{
    throw new InvalidDataException("HTTPS certificate key file not found: " + certificateKeyPath);
}

var modelsConfigPath = Path.Combine(root, "models.json");
if (!File.Exists(modelsConfigPath))
{
    throw new InvalidDataException("Missing models.json");
}

var modelsConfig = JsonSerializer.Deserialize<ModelsConfig>(File.ReadAllText(modelsConfigPath), json)
    ?? throw new InvalidDataException("Invalid models.json");
modelsConfig.Validate();

var modelDirectory = modelsConfig.ResolveDirectory(root);
Directory.CreateDirectory(modelDirectory);

using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(modelsConfig.DownloadTimeoutMinutes) };
var faceModels = PrepareModels(modelsConfig.Face, "face").GetAwaiter().GetResult();
var plateModels = PrepareModels(modelsConfig.Plate, "plate").GetAwaiter().GetResult();

using var detectors = new Detectors(faceModels, plateModels);
var builder = WebApplication.CreateBuilder(
    args.Where(x => x is not ("--skip" or "--server" or "--web" or "--gui")).ToArray());
var host = settings.Address.Contains(':') ? $"[{settings.Address}]" : settings.Address;
var scheme = settings.Https ? "https" : "http";
builder.WebHost.UseUrls($"{scheme}://{host}:{settings.Port}");

long limit = settings.MaxUploadMiB * 1024L * 1024;
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = limit + 65536;

    if (certificatePath is not null)
    {
        options.ConfigureHttpsDefaults(https =>
            https.ServerCertificate = LoadHttpsCertificate(certificatePath, certificateKeyPath, settings.CertificatePassword));
    }
});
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

app.StartAsync().GetAwaiter().GetResult();

var displayHost = settings.Address is "0.0.0.0" or "::" ? "127.0.0.1" : host;
var appUrl = $"{scheme}://{displayHost}:{settings.Port}/";

if (launchMode == LaunchMode.Gui)
{
    var consoleHidden = HideOwnedConsoleWindow();

    if (ShowGuiWindow(appUrl, app, out var guiError))
    {
        app.StopAsync().GetAwaiter().GetResult();
        return;
    }

    if (consoleHidden)
    {
        RestoreConsoleWindow();
    }

    Console.Error.WriteLine($"GUI unavailable: {guiError}. Falling back to the browser.");
    launchMode = LaunchMode.Web;
}

if (launchMode == LaunchMode.Web)
{
    OpenBrowser(appUrl);
}

Console.WriteLine($"ImageAnonymizer is running at {appUrl}");
app.WaitForShutdownAsync().GetAwaiter().GetResult();

static bool ShowGuiWindow(string url, WebApplication app, out string? error)
{
    error = null;

    if (OperatingSystem.IsLinux()
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
    {
        error = "no display detected";
        return false;
    }

    if (!OperatingSystem.IsWindows())
    {
        try
        {
            var window = CreateGuiWindow(url);
            CloseWithApp(window, app, static () => false);
            window.WaitForClose();
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    // WebView2 requires an STA thread and the main thread's apartment cannot be
    // changed after startup, so run the window on its own STA thread.
    PhotinoWindow? guiWindow = null;
    Exception? failure = null;
    var windowClosed = false;
    using var created = new ManualResetEventSlim();
    using var closed = new ManualResetEventSlim();

    var thread = new Thread(() =>
    {
        try
        {
            guiWindow = CreateGuiWindow(url);
            created.Set();
            guiWindow.WaitForClose();
        }
        catch (Exception exception)
        {
            failure = exception;
            created.Set();
        }
        finally
        {
            Volatile.Write(ref windowClosed, true);
            closed.Set();
        }
    });

    thread.IsBackground = true;
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    created.Wait();

    if (failure is not null || guiWindow is null)
    {
        error = failure?.Message ?? "window creation failed";
        return false;
    }

    CloseWithApp(guiWindow, app, () => Volatile.Read(ref windowClosed));
    closed.Wait();

    if (failure is not null)
    {
        error = failure.Message;
        return false;
    }

    return true;
}

static PhotinoWindow CreateGuiWindow(string url)
{
    // Give the web view its own profile folder instead of Photino's shared default.
    var profileDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ImageAnonymizer");
    Directory.CreateDirectory(profileDirectory);

    var window = new PhotinoWindow()
        .SetLogVerbosity(0)
        .SetTemporaryFilesPath(profileDirectory)
        .SetTitle("ImageAnonymizer")
        .SetUseOsDefaultSize(false)
        .SetSize(1200, 860)
        .SetMinSize(480, 480)
        .SetResizable(true)
        .Center()
        .SetDevToolsEnabled(false);

    if (OperatingSystem.IsWindows())
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "web", "logo.ico");
        if (File.Exists(iconPath))
        {
            window.SetIconFile(iconPath);
        }
    }

    return window.Load(url);
}

static void CloseWithApp(PhotinoWindow window, WebApplication app, Func<bool> isClosed)
{
    app.Lifetime.ApplicationStopping.Register(() =>
    {
        if (isClosed())
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch
        {
            // The window may already be closed.
        }
    });
}

static void OpenBrowser(string url)
{
    try
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        else if (OperatingSystem.IsMacOS())
        {
            Process.Start("open", url);
        }
        else
        {
            Process.Start("xdg-open", url);
        }
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Could not open the browser: {exception.Message}");
        Console.WriteLine($"Open {url} in a browser.");
    }
}

static bool HideOwnedConsoleWindow()
{
    if (!OperatingSystem.IsWindows())
    {
        return false;
    }

    try
    {
        var window = NativeConsole.GetConsoleWindow();
        var processes = new uint[2];

        // Hide the console only when it belongs to this process alone (double-click launch),
        // so an existing terminal window is left alone.
        if (window != IntPtr.Zero && NativeConsole.GetConsoleProcessList(processes, (uint)processes.Length) == 1)
        {
            NativeConsole.ShowWindow(window, 0);
            return true;
        }
    }
    catch
    {
        // Hiding the console is cosmetic.
    }

    return false;
}

static void RestoreConsoleWindow()
{
    try
    {
        var window = NativeConsole.GetConsoleWindow();
        if (window != IntPtr.Zero)
        {
            NativeConsole.ShowWindow(window, 5);
        }
    }
    catch
    {
        // Restoring the console is cosmetic.
    }
}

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

async Task<List<string>> PrepareModels(List<ModelSettings> candidates, string kind)
{
    var ready = new List<string>();

    foreach (var model in candidates)
    {
        var path = Path.Combine(modelDirectory, model.File);

        try
        {
            await Download(model, path);
            ready.Add(path);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Console.Error.WriteLine($"Could not prepare {kind} model {model.File}: {exception.Message}");
        }
    }

    if (ready.Count == 0)
    {
        throw new InvalidDataException($"No usable {kind} model in models.json");
    }

    return ready;
}

async Task Download(ModelSettings model, string path)
{
    if (File.Exists(path))
    {
        VerifyChecksum(path, model);
        return;
    }

    if (string.IsNullOrWhiteSpace(model.Url))
    {
        throw new InvalidDataException($"Model file not found: {model.File}");
    }

    Console.WriteLine($"Downloading {model.File}...");
    var temporaryPath = path + ".tmp";

    try
    {
        using (var response = await client.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();

            await using var file = File.Create(temporaryPath);
            await response.Content.CopyToAsync(file);
        }

        VerifyChecksum(temporaryPath, model);
        File.Move(temporaryPath, path, true);
    }
    finally
    {
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }
    }
}

static void VerifyChecksum(string path, ModelSettings model)
{
    if (model.Sha256 is null)
    {
        return;
    }

    using var file = File.OpenRead(path);
    var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));

    if (!hash.Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException("Model checksum mismatch: " + model.File);
    }
}

static string? ResolveOptionalPath(string root, string? path) =>
    string.IsNullOrWhiteSpace(path)
        ? null
        : Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(root, path));

static X509Certificate2 LoadHttpsCertificate(string path, string? keyPath, string? password)
{
    X509Certificate2 certificate;

    if (Path.GetExtension(path).ToLowerInvariant() is ".pem" or ".crt")
    {
        certificate = X509Certificate2.CreateFromPemFile(path, keyPath ?? path);
    }
    else
    {
        certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password);
    }

    if (!certificate.HasPrivateKey)
    {
        certificate.Dispose();
        throw new InvalidDataException("HTTPS certificate has no private key: " + path);
    }

    return certificate;
}

class ModelsConfig
{
    [JsonPropertyName("download_timeout_minutes")]
    public int DownloadTimeoutMinutes { get; set; }

    [JsonPropertyName("path")]
    public string ModelPath { get; set; } = "./";

    [JsonPropertyName("face")]
    public List<ModelSettings> Face { get; set; } = [];

    [JsonPropertyName("plate")]
    public List<ModelSettings> Plate { get; set; } = [];

    public string ResolveDirectory(string root)
    {
        var path = Path.IsPathFullyQualified(ModelPath)
            ? ModelPath
            : Path.Combine(root, ModelPath);
        return Path.GetFullPath(path);
    }

    public void Validate()
    {
        if (DownloadTimeoutMinutes is < 1 or > 60)
        {
            throw new InvalidDataException("Invalid download_timeout_minutes in models.json");
        }

        if (string.IsNullOrWhiteSpace(ModelPath))
        {
            throw new InvalidDataException("Invalid path in models.json");
        }

        ValidateModels(Face, "face");
        ValidateModels(Plate, "plate");
    }

    private static void ValidateModels(List<ModelSettings> models, string name)
    {
        if (models is null || models.Count == 0)
        {
            throw new InvalidDataException($"No {name} models in models.json");
        }

        for (int i = 0; i < models.Count; i++)
        {
            if (models[i] is null)
            {
                throw new InvalidDataException($"Invalid {name}[{i}] model settings in models.json");
            }

            models[i].Validate($"{name}[{i}]");
        }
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
            || !string.IsNullOrWhiteSpace(Url) && (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            || string.IsNullOrWhiteSpace(Url) && Sha256 is null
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
    public bool Https { get; set; }
    public string? CertificatePath { get; set; }
    public string? CertificateKeyPath { get; set; }
    public string? CertificatePassword { get; set; }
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
            || Https && string.IsNullOrWhiteSpace(CertificatePath) && !string.IsNullOrWhiteSpace(CertificateKeyPath)
            || MaxResolution is < 0 or > 8192
            || MaxUploadMiB is < 1 or > 100
            || !(FaceConfidence is >= .1f and <= 1f)
            || !(PlateConfidence is >= .1f and <= 1f))
        {
            throw new InvalidDataException("Invalid settings.json");
        }
    }
}

enum LaunchMode
{
    Api,
    Web,
    Gui
}

static class NativeConsole
{
    [DllImport("kernel32.dll")]
    public static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll")]
    public static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr window, int command);
}
