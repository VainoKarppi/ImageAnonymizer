using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting.WindowsServices;
using System.Diagnostics;
using System.Globalization;
using static StartupSettings;

if (!CliOptions.TryParse(args, out var cli, out var argumentError))
{
    Console.Error.WriteLine(argumentError);
    Console.Error.WriteLine();
    Console.Error.WriteLine(CliOptions.Usage);
    return 2;
}

if (cli.Help)
{
    Console.WriteLine(CliOptions.Usage);
    return 0;
}

var server = cli.Server;
var desktopChild = cli.DesktopChild;
var batch = cli.HasBatch;
AppLog.Verbose = cli.Verbose;
if (OperatingSystem.IsWindows() && server && WindowsServiceHelpers.IsWindowsService())
{
    AppLog.EventLogSource = "ImageAnonymizer";
}

if (OperatingSystem.IsWindows() && (server || batch))
{
    WindowsConsole.Connect();
}

if (cli.LogToFile)
{
    AppLog.EnableFileLog(cli.LogFilePath, AppContext.BaseDirectory);
}

try
{
    cli.ApplyTo(new Settings());
}
catch (ArgumentException error)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

var hostExecutable = Environment.ProcessPath ?? "";
var isDotnetHost = Path.GetFileNameWithoutExtension(hostExecutable)
    .Equals("dotnet", StringComparison.OrdinalIgnoreCase);

if (!server && !desktopChild && !batch && OperatingSystem.IsWindows() && !isDotnetHost)
{
    // The Windows desktop window runs in a detached child so a console host
    // returns immediately and never shows Photino output. When launched through
    // the dotnet host (dotnet run, VS Code debugging), run in-process instead.
    WindowsConsole.HideOwnedConsoleWindow();

    try
    {
        var executable = Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Cannot locate the executable.");
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--desktop");
        foreach (var arg in args) startInfo.ArgumentList.Add(arg);
        Process.Start(startInfo);
        return 0;
    }
    catch (Exception error)
    {
        WindowsConsole.ShowStartupError(cli.Verbose ? error.ToString() : error.Message);
        return 1;
    }
}

AppLog.Debug($"Starting ImageAnonymizer ({args.Length} argument(s)): {RedactArgs(args)}");

static string RedactArgs(string[] arguments)
{
    var result = new List<string>(arguments.Length);
    for (int i = 0; i < arguments.Length; i++)
    {
        var argument = arguments[i];
        if (argument == "--certificate-password")
        {
            result.Add(argument);
            if (i + 1 < arguments.Length) result.Add("***");
            i++;
        }
        else if (argument.StartsWith("--certificate-password=", StringComparison.Ordinal))
        {
            result.Add("--certificate-password=***");
        }
        else
        {
            result.Add(argument);
        }
    }
    return string.Join(' ', result);
}

try
{
    return Run(server, cli);
}
catch (Exception error)
{
    if (OperatingSystem.IsWindows() && !server && !batch)
        WindowsConsole.ShowStartupError(cli.Verbose ? error.ToString() : error.Message);
    else
        AppLog.Error(cli.Verbose ? error.ToString() : error.Message);
    return 1;
}

static int Run(bool server, CliOptions cli)
{
    var root = AppContext.BaseDirectory;
    SupportedLanguages.Load(root);
    AppLog.Debug($"Application folder: {root}");
    if (cli.HasBatch) return BatchRunner.Run(root, cli);

    var settings = LoadSettings(root, interactive: server, cli, local: !server);
    AppLog.Debug(
        $"Effective settings: address={settings.Address}, port={settings.Port}, https={settings.Https}, " +
        $"defaultLanguage={settings.DefaultLanguage}, autoProcess={settings.AutoProcess}, autoDownload={settings.AutoDownload}, " +
        $"maxResolution={settings.MaxResolution}, maxUploadMiB={settings.MaxUploadMiB}, " +
        $"faces={settings.Faces}, plates={settings.Plates}, faceConfidence={settings.FaceConfidence}, " +
        $"plateConfidence={settings.PlateConfidence}, maxParallelJobs={settings.MaxParallelJobs}, " +
        $"jobRetentionMinutes={settings.JobRetentionMinutes}");
    var address = System.Net.IPAddress.Parse(settings.Address);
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
    var maxParallelJobs = settings.EffectiveMaxParallelJobs(limitByDefault: true);
    var intraOpThreads = Math.Max(1, Environment.ProcessorCount / maxParallelJobs);
    AppLog.Debug($"Worker pool: maxParallelJobs={maxParallelJobs}, intraOpThreads={intraOpThreads}");
    using var hub = new ProcessingHub(detectors, maxParallelJobs);
    using var jobs = new JobManager(hub, TimeSpan.FromMinutes(settings.JobRetentionMinutes));
    var app = BuildApp(settings.Port);
    try
    {
        app.StartAsync().GetAwaiter().GetResult();
    }
    catch (IOException error) when (!server && error.InnerException is AddressInUseException)
    {
        AppLog.Debug($"Port {settings.Port} is in use ({error.Message}); using a free port for this window.");
        // Let the OS allocate and bind a free port in one operation for this window.
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        app = BuildApp(0);
        app.StartAsync().GetAwaiter().GetResult();
    }

    AppLog.Debug($"Listening on {app.Urls.Single()}/");

    if (server)
    {
        Console.WriteLine($"Web UI and API listening on {app.Urls.Single()}/");
        Console.WriteLine("Press Ctrl+C to stop.");
        app.WaitForShutdownAsync().GetAwaiter().GetResult();
        return 0;
    }
    else
    {
        // Wildcard bind addresses are not valid WebView destinations.
        var host = address.Equals(System.Net.IPAddress.Any) ? System.Net.IPAddress.Loopback
            : address.Equals(System.Net.IPAddress.IPv6Any) ? System.Net.IPAddress.IPv6Loopback
            : address;
        var url = new UriBuilder(settings.Https ? "https" : "http", host.ToString(), new Uri(app.Urls.Single()).Port);
        AppLog.Debug($"Opening desktop window at {url.Uri.AbsoluteUri}");
        DesktopHost.Run(app, url.Uri.AbsoluteUri);
        AppLog.Debug("Desktop window closed.");
        return 0;
    }

    WebApplication BuildApp(int port)
    {
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        if (!cli.Verbose)
        {
            builder.Logging.ClearProviders();
        }
        else
        {
            builder.Logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
        }
        if (OperatingSystem.IsWindows())
        {
            builder.Services.AddWindowsService(options => options.ServiceName = "ImageAnonymizer");
        }
        long limit = settings.MaxUploadMiB * 1024L * 1024;
        // /jobs accepts a batch of files in one request; /blur still checks its single-file limit.
        long requestLimit = Math.Min(limit * 8, 256L * 1024 * 1024) + 65536;
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = requestLimit;

            // The local WebView must never inherit network endpoints from the environment.
            options.Configure(new ConfigurationBuilder().Build());
            if (certificatePath is not null)
            {
                options.ConfigureHttpsDefaults(https =>
                    https.ServerCertificate = LoadHttpsCertificate(certificatePath, certificateKeyPath, settings.CertificatePassword));
            }

            options.Listen(address, port, endpoint =>
            {
                if (settings.Https) endpoint.UseHttps();
            });
        });
        builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = requestLimit);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default));

        var app = builder.Build();
        if (cli.Verbose)
        {
            app.Use(async (context, next) =>
            {
                var started = Stopwatch.GetTimestamp();
                AppLog.Debug($"HTTP {context.Request.Method} {context.Request.Path}{context.Request.QueryString}");
                try
                {
                    await next();
                }
                catch (Exception error)
                {
                    AppLog.Error("Unhandled request error", error);
                    throw;
                }

                AppLog.Debug(
                    $"HTTP {context.Request.Method} {context.Request.Path} -> {context.Response.StatusCode} " +
                    $"in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms");
            });
        }
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });
        app.MapInterface(root, settings, limit, maxParallelJobs, local: !server);
        app.MapBlur(settings, limit, hub);
        app.MapJobs(jobs, settings, limit);
        return app;
    }
}
