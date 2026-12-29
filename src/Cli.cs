using System.Globalization;
using System.Net;

sealed class CliOptions
{
    static readonly HashSet<string> BoolOptions = new(StringComparer.Ordinal)
    {
        "--auto-process", "--auto-download", "--https", "--faces", "--plates",
        "--enable-output-format-selection"
    };

    static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "--address", "--port", "--default-language", "--auto-process", "--auto-download",
        "--https", "--certificate-path", "--certificate-key-path", "--certificate-password",
        "--max-resolution", "--enable-output-format-selection", "--output-format",
        "--max-upload-mib", "--face-confidence", "--plate-confidence",
        "--faces", "--plates", "--max-parallel-jobs", "--job-retention-minutes"
    };

    public bool Help { get; private set; }
    public bool Verbose { get; private set; }
    public bool Server { get; private set; }
    public bool DesktopChild { get; private set; }
    public bool SkipSetup { get; private set; }
    public bool LogToFile { get; private set; }
    public string? LogFilePath { get; private set; }
    public string? Input { get; private set; }
    public string? Output { get; private set; }
    public string? Mode { get; private set; }
    public bool HasBatch => Input is not null || Output is not null;
    public Dictionary<string, string> Overrides { get; } = new(StringComparer.Ordinal);
    public bool HasOverrides => Overrides.Count > 0;

    public static string Usage =>
        """
        Usage: ImageAnonymizer [options]

        Launch modes:
          (no arguments)             Open the local desktop window.
          --server                   Serve the web UI and API from this console.
          --help                     Show this help.
          --verbose                  Print debug messages and full error details.
          --skip-setup               Skip first-run prompts and use default settings.
          --log-file [path]          Also write logs to a file (default ImageAnonymizer.log
                                     next to the executable, capped at 2 MiB).

        Batch conversion (exit codes: 0 success, 1 processing/input error, 2 invalid arguments):
          --input <path>             Image file or folder to convert (requires --output)
          --output <path>            Output file (png, jpeg, webp), or folder for batch conversion
          --mode <blur|pixelate|solid>  Masking method for batch conversion (default blur)

        Settings overrides (apply to this run only, instead of settings.json):
          --address <ip>             Bind address (default 127.0.0.1)
          --port <1-65535>           Server port (default 5088)
          --default-language <lang>  en, fi, de, fr, sv, es or automatic (default en)
          --auto-process <bool>      Process images on upload (default true)
          --auto-download <bool>     Download results automatically (default false)
          --https <bool>             Enable HTTPS (default false)
          --certificate-path <path>  HTTPS certificate (PFX/P12 or PEM/CRT)
          --certificate-key-path <path>  Separate PEM key, if needed
          --certificate-password <password>  PFX/P12 password, if needed
          --max-resolution <0-8192>  Maximum output resolution, 0 = original (default 1440)
          --enable-output-format-selection <bool>  Allow choosing output format in UI/API (default false)
          --output-format <png|jpeg|webp>  Default output format (default png)
          --max-upload-mib <1-100>   Maximum upload size in MiB (default 15)
          --face-confidence <0.1-1>  Face confidence threshold (default 0.7)
          --plate-confidence <0.1-1> Plate confidence threshold (default 0.5)
          --faces <bool>             Enable face detection (default true)
          --plates <bool>            Enable plate detection (default true)
          --max-parallel-jobs <0-256>  Concurrent image jobs, 0 = automatic (default 0)
          --job-retention-minutes <1-1440>  Async job result lifetime (default 30)

        Boolean values accept true/false, yes/no or 1/0. For a boolean option a
        missing value means true, and --option=value is also supported.
        """;

    public static bool TryParse(string[] args, out CliOptions options, out string error)
    {
        options = new CliOptions();
        error = "";

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            switch (arg)
            {
                case "--help" or "-h":
                    options.Help = true;
                    continue;
                case "--verbose":
                    options.Verbose = true;
                    continue;
                case "--server":
                    options.Server = true;
                    continue;
                case "--desktop":
                    options.DesktopChild = true;
                    continue;
                case "--skip-setup" or "--skip":
                    options.SkipSetup = true;
                    continue;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unknown argument: {arg}";
                return false;
            }

            var name = arg;
            string? value = null;
            var equals = arg.IndexOf('=');
            if (equals >= 0)
            {
                name = arg[..equals];
                value = arg[(equals + 1)..];
            }

            if (name == "--log-file")
            {
                if (value is null)
                {
                    value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                        ? args[++i]
                        : "";
                }
                options.LogToFile = true;
                options.LogFilePath = string.IsNullOrWhiteSpace(value) ? null : value;
                continue;
            }

            if (name is "--input" or "--output" or "--mode")
            {
                if (value is null)
                {
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        error = $"Missing value for {name}";
                        return false;
                    }

                    value = args[++i];
                }

                if (string.IsNullOrWhiteSpace(value))
                {
                    error = $"Missing value for {name}";
                    return false;
                }

                switch (name)
                {
                    case "--input": options.Input = value; break;
                    case "--output": options.Output = value; break;
                    case "--mode": options.Mode = value; break;
                }
                continue;
            }

            if (!ValueOptions.Contains(name))
            {
                error = $"Unknown option: {name}";
                return false;
            }

            if (value is null)
            {
                if (BoolOptions.Contains(name))
                {
                    value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                        ? args[++i]
                        : "true";
                }
                else
                {
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        error = $"Missing value for {name}";
                        return false;
                    }

                    value = args[++i];
                }
            }

            options.Overrides[name] = value;
        }

        if ((options.Input is null) != (options.Output is null))
        {
            error = options.Input is null ? "--output requires --input." : "--input requires --output.";
            return false;
        }

        if (options.HasBatch && (options.Server || options.DesktopChild))
        {
            error = "--input and --output cannot be combined with --server or --desktop.";
            return false;
        }

        if (options.Mode is not null && options.Mode is not ("blur" or "pixelate" or "solid"))
        {
            error = $"Invalid value for --mode: {options.Mode}";
            return false;
        }

        if (options.Mode is not null && !options.HasBatch)
        {
            error = "--mode requires --input and --output.";
            return false;
        }

        return true;
    }

    public void ApplyTo(Settings settings)
    {
        foreach (var (name, value) in Overrides)
        {
            switch (name)
            {
                case "--address":
                    if (!IPAddress.TryParse(value, out _))
                        throw new ArgumentException($"Invalid value for {name}: {value}");
                    settings.Address = value;
                    break;
                case "--port":
                    settings.Port = ParseInt(name, value, 1, 65535);
                    break;
                case "--default-language":
                    if (!Settings.IsSupportedLanguage(value))
                        throw new ArgumentException($"Invalid value for {name}: {value}");
                    settings.DefaultLanguage = value;
                    break;
                case "--auto-process":
                    settings.AutoProcess = ParseBool(name, value);
                    break;
                case "--auto-download":
                    settings.AutoDownload = ParseBool(name, value);
                    break;
                case "--https":
                    settings.Https = ParseBool(name, value);
                    break;
                case "--certificate-path":
                    settings.CertificatePath = EmptyToNull(value);
                    break;
                case "--certificate-key-path":
                    settings.CertificateKeyPath = EmptyToNull(value);
                    break;
                case "--certificate-password":
                    settings.CertificatePassword = EmptyToNull(value);
                    break;
                case "--max-resolution":
                    settings.MaxResolution = ParseInt(name, value, 0, 8192);
                    break;
                case "--enable-output-format-selection":
                    settings.EnableOutputFormatSelection = ParseBool(name, value);
                    break;
                case "--output-format":
                    if (!Settings.IsSupportedOutputFormat(value))
                        throw new ArgumentException($"Invalid value for {name}: {value}");
                    settings.OutputFormat = value.Trim().ToLowerInvariant();
                    break;
                case "--max-upload-mib":
                    settings.MaxUploadMiB = ParseInt(name, value, 1, 100);
                    break;
                case "--face-confidence":
                    settings.FaceConfidence = ParseFloat(name, value);
                    break;
                case "--plate-confidence":
                    settings.PlateConfidence = ParseFloat(name, value);
                    break;
                case "--faces":
                    settings.Faces = ParseBool(name, value);
                    break;
                case "--plates":
                    settings.Plates = ParseBool(name, value);
                    break;
                case "--max-parallel-jobs":
                    settings.MaxParallelJobs = ParseInt(name, value, 0, 256);
                    break;
                case "--job-retention-minutes":
                    settings.JobRetentionMinutes = ParseInt(name, value, 1, 1440);
                    break;
            }
        }
    }

    static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    static int ParseInt(string name, string value, int min, int max) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max
            ? number
            : throw new ArgumentException($"Invalid value for {name}: {value}");

    static float ParseFloat(string name, string value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= .1f and <= 1f
            ? number
            : throw new ArgumentException($"Invalid value for {name}: {value}");

    static bool ParseBool(string name, string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "true" or "yes" or "1" or "on" => true,
            "false" or "no" or "0" or "off" => false,
            _ => throw new ArgumentException($"Invalid value for {name}: {value}")
        };
}
