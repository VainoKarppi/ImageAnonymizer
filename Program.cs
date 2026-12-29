using Microsoft.AspNetCore.Http.Features;
using Microsoft.OpenApi;
using static StartupSettings;

if (OperatingSystem.IsWindows() && args.Length > 0)
{
    WindowsConsole.Connect();
}

if (args is not ([] or ["--server"]))
{
    Console.Error.WriteLine("Usage: ImageAnonymizer [--server]");
    return 2;
}

var server = args.Length == 1;
try
{
    Run(server);
    return 0;
}
catch (Exception error)
{
    if (OperatingSystem.IsWindows() && !server)
        WindowsConsole.ShowStartupError(error.Message);
    else
        Console.Error.WriteLine(error.Message);
    return 1;
}

static void Run(bool server)
{
    var root = AppContext.BaseDirectory;
    var settings = server ? LoadServer(root) : new Settings();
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

    using var detectors = ModelLoader.Load(root);
    var builder = WebApplication.CreateBuilder(Array.Empty<string>());
    if (!server)
    {
        builder.Logging.ClearProviders();
    }
    long limit = settings.MaxUploadMiB * 1024L * 1024;
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.Limits.MaxRequestBodySize = limit + 65536;

        // The local WebView must never inherit network endpoints from the environment.
        options.Configure(new ConfigurationBuilder().Build());
        var address = server ? System.Net.IPAddress.Parse(settings.Address) : System.Net.IPAddress.Loopback;
        if (certificatePath is not null)
        {
            options.ConfigureHttpsDefaults(https =>
                https.ServerCertificate = LoadHttpsCertificate(certificatePath, certificateKeyPath, settings.CertificatePassword));
        }

        options.Listen(address, server ? settings.Port : 0, endpoint =>
        {
            if (settings.Https) endpoint.UseHttps();
        });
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

    app.MapInterface(root, settings, limit);
    using var gate = new SemaphoreSlim(1);
    app.MapBlur(settings, limit, detectors, gate);

    app.StartAsync().GetAwaiter().GetResult();

    if (server)
    {
        Console.WriteLine($"Web UI and API listening on {app.Urls.Single()}/");
        Console.WriteLine("Press Ctrl+C to stop.");
        app.WaitForShutdownAsync().GetAwaiter().GetResult();
    }
    else
    {
        DesktopHost.Run(app, app.Urls.Single() + "/");
    }
}
