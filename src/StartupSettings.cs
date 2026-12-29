using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

static class StartupSettings
{
    public const string LocalSettingsFileName = "settings-local.json";

    public static Settings LoadSettings(string root, bool interactive, CliOptions cli, bool local = false)
    {
        var path = Path.Combine(root, local ? LocalSettingsFileName : "settings.json");
        var exists = File.Exists(path);
        if (local && !exists)
        {
            var shared = Path.Combine(root, "settings.json");
            if (File.Exists(shared))
            {
                File.Copy(shared, path);
                exists = true;
                AppLog.Debug($"Copied settings.json to {path}");
            }
        }

        AppLog.Debug($"Settings file: {path} ({(exists ? "loaded" : "missing, using defaults")})");
        var settings = exists
            ? JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.Settings)
                ?? throw new InvalidDataException("Invalid settings.json")
            : new Settings();

        // Saved settings are used directly; only a missing file starts the setup prompts.
        // Services have no terminal, and command-line overrides configure this run without saving.
        var edit = interactive && !cli.SkipSetup && !Console.IsInputRedirected && !cli.HasOverrides && !exists;
        if (edit)
        {
            AppLog.Debug("Interactive settings editor requested.");
            Console.WriteLine("ImageAnonymizer server (Enter accepts defaults)");
            Configure(settings);
        }

        settings.Validate();
        if (!exists || edit)
        {
            SaveSettings(path, settings);
        }

        if (cli.HasOverrides)
        {
            cli.ApplyTo(settings);
            settings.Validate();
            AppLog.Debug("Applied command-line overrides: " + string.Join(", ",
                cli.Overrides.Select(pair => $"{pair.Key}={(pair.Key == "--certificate-password" ? "***" : pair.Value)}")));
        }

        return settings;
    }

    public static void SaveSettings(string path, Settings settings)
    {
        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.Settings);
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
        AppLog.Debug($"Saved settings to {path}");
    }

    static void Configure(Settings settings)
    {
        settings.Address = Ask("Bind IP (127.0.0.1 for local access, LAN IP for other devices)",
            settings.Address, x => System.Net.IPAddress.TryParse(x, out _));
        settings.Port = AskInt("Server port", settings.Port, 1, 65535);
        settings.DefaultLanguage = Ask(
            $"Default language ({string.Join(", ", SupportedLanguages.Codes)}, automatic)",
            settings.DefaultLanguage, Settings.IsSupportedLanguage);
        settings.MaxResolution = AskInt("Maximum output resolution (0 = original)", settings.MaxResolution, 0, 8192);
        settings.EnableOutputFormatSelection = AskBool("Allow selecting output format", settings.EnableOutputFormatSelection);
        if (settings.EnableOutputFormatSelection)
        {
            settings.OutputFormat = Ask(
                "Default output format (png, jpeg, webp)",
                settings.OutputFormat,
                Settings.IsSupportedOutputFormat);
        }
        settings.MaxUploadMiB = AskInt("Maximum upload MiB", settings.MaxUploadMiB, 1, 100);
        settings.MaxParallelJobs = AskInt("Maximum parallel jobs (0 = automatic)", settings.MaxParallelJobs, 0, 256);
        settings.FaceConfidence = AskConfidence("Face confidence", settings.FaceConfidence);
        settings.PlateConfidence = AskConfidence("Plate confidence", settings.PlateConfidence);
        settings.Faces = AskBool("Enable faces", settings.Faces);
        settings.Plates = AskBool("Enable plates", settings.Plates);
        settings.Https = AskBool("Enable HTTPS", settings.Https);

        if (!settings.Https) return;
        if (settings.CertificatePath is not null && !AskBool("Change saved certificate", false)) return;

        var certificate = Ask("Certificate path (PFX/PEM, empty for development certificate)", "", _ => true);
        settings.CertificatePath = certificate.Length == 0 ? null : certificate;
        settings.CertificateKeyPath = null;
        settings.CertificatePassword = null;
        if (settings.CertificatePath is null) return;

        var key = Ask("Certificate key path (optional, for separate PEM key)", "", _ => true);
        settings.CertificateKeyPath = key.Length == 0 ? null : key;
        var password = Ask("Certificate password (optional)", "", _ => true);
        settings.CertificatePassword = password.Length == 0 ? null : password;
    }

    static bool YesNo(string value) => value is "y" or "n";

    static bool AskBool(string label, bool current) =>
        Ask(label + " (y/n)", current ? "y" : "n", YesNo) == "y";

    static int AskInt(string label, int current, int min, int max) =>
        int.Parse(Ask(label, current.ToString(), x => int.TryParse(x, out var n) && n >= min && n <= max));

    static float AskConfidence(string label, float current) =>
        float.Parse(Ask(label, current.ToString(CultureInfo.InvariantCulture), ValidConfidence), CultureInfo.InvariantCulture);

    static bool ValidConfidence(string value) =>
        float.TryParse(value, CultureInfo.InvariantCulture, out var number)
        && number is >= .1f and <= 1f;

    static string Ask(string label, string fallback, Func<string, bool> isValid)
    {
        while (true)
        {
            Console.Write($"{label} [{fallback}]: ");
            Console.Out.Flush();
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

    public static string? ResolveOptionalPath(string root, string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(root, path));

    public static X509Certificate2 LoadHttpsCertificate(string path, string? keyPath, string? password)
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
}

class Settings
{
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5088;
    public string DefaultLanguage { get; set; } = "en";
    public bool AutoProcess { get; set; } = true;
    public bool AutoDownload { get; set; }
    public bool Https { get; set; }
    public string? CertificatePath { get; set; }
    public string? CertificateKeyPath { get; set; }
    public string? CertificatePassword { get; set; }
    public int MaxResolution { get; set; } = 1440;
    public bool EnableOutputFormatSelection { get; set; }
    public string OutputFormat { get; set; } = "png";
    public int MaxUploadMiB { get; set; } = 15;
    public float FaceConfidence { get; set; } = .7f;
    public float PlateConfidence { get; set; } = .5f;
    public bool Faces { get; set; } = true;
    public bool Plates { get; set; } = true;
    public int MaxParallelJobs { get; set; }
    public int JobRetentionMinutes { get; set; } = 30;

    // 0 = automatic: command-line batch conversion uses every core, while the
    // HTTP server keeps headroom so the UI stays responsive.
    public int EffectiveMaxParallelJobs(bool limitByDefault)
    {
        if (MaxParallelJobs > 0) return MaxParallelJobs;
        var cores = Math.Max(1, Environment.ProcessorCount);
        return limitByDefault ? Math.Max(1, cores / 2) : cores;
    }

    public void CopyFrom(Settings other)
    {
        Address = other.Address;
        Port = other.Port;
        DefaultLanguage = other.DefaultLanguage;
        AutoProcess = other.AutoProcess;
        AutoDownload = other.AutoDownload;
        Https = other.Https;
        CertificatePath = other.CertificatePath;
        CertificateKeyPath = other.CertificateKeyPath;
        CertificatePassword = other.CertificatePassword;
        MaxResolution = other.MaxResolution;
        EnableOutputFormatSelection = other.EnableOutputFormatSelection;
        OutputFormat = other.OutputFormat;
        MaxUploadMiB = other.MaxUploadMiB;
        FaceConfidence = other.FaceConfidence;
        PlateConfidence = other.PlateConfidence;
        Faces = other.Faces;
        Plates = other.Plates;
        MaxParallelJobs = other.MaxParallelJobs;
        JobRetentionMinutes = other.JobRetentionMinutes;
    }

    public static bool IsSupportedLanguage(string? language) =>
        language?.Trim().ToLowerInvariant() is "auto" or "automatic" || SupportedLanguages.IsSupported(language);

    public static bool IsSupportedOutputFormat(string? format) =>
        format?.Trim().ToLowerInvariant() is "png" or "jpeg" or "webp";

    public void Validate()
    {
        DefaultLanguage = IsSupportedLanguage(DefaultLanguage) ? DefaultLanguage.Trim().ToLowerInvariant() : SupportedLanguages.Default;
        if (DefaultLanguage == "auto") DefaultLanguage = "automatic";
        OutputFormat = IsSupportedOutputFormat(OutputFormat) ? OutputFormat.Trim().ToLowerInvariant() : "png";

        if (!System.Net.IPAddress.TryParse(Address, out _)
            || Port is < 1 or > 65535
            || Https && string.IsNullOrWhiteSpace(CertificatePath) && !string.IsNullOrWhiteSpace(CertificateKeyPath)
            || MaxResolution is < 0 or > 8192
            || MaxUploadMiB is < 1 or > 100
            || !(FaceConfidence is >= .1f and <= 1f)
            || !(PlateConfidence is >= .1f and <= 1f)
            || MaxParallelJobs is < 0 or > 256
            || JobRetentionMinutes is < 1 or > 1440)
        {
            throw new InvalidDataException("Invalid settings.json");
        }
    }
}
