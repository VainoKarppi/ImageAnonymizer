using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

static class StartupSettings
{
    public static Settings LoadSettings(string root, bool interactive, CliOptions cli)
    {
        var path = Path.Combine(root, "settings.json");
        var exists = File.Exists(path);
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
            var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.Settings);
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, true);
            AppLog.Debug($"Saved settings to {path}");
        }

        if (cli.HasOverrides)
        {
            cli.ApplyTo(settings);
            settings.Validate();
            AppLog.Debug("Applied command-line overrides: " + string.Join(", ",
                cli.Overrides.Select(pair => $"{pair.Key}={pair.Value}")));
        }

        return settings;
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
        settings.MaxUploadMiB = AskInt("Maximum upload MiB", settings.MaxUploadMiB, 1, 100);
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
    public int MaxUploadMiB { get; set; } = 15;
    public float FaceConfidence { get; set; } = .7f;
    public float PlateConfidence { get; set; } = .5f;
    public bool Faces { get; set; } = true;
    public bool Plates { get; set; } = true;

    public static bool IsSupportedLanguage(string? language) =>
        language?.Trim().ToLowerInvariant() is "auto" or "automatic" || SupportedLanguages.IsSupported(language);

    public void Validate()
    {
        DefaultLanguage = IsSupportedLanguage(DefaultLanguage) ? DefaultLanguage.Trim().ToLowerInvariant() : SupportedLanguages.Default;
        if (DefaultLanguage == "auto") DefaultLanguage = "automatic";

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
