using System.Text.Json;
using System.Text.Json.Serialization;

static class ModelLoader
{
    public static Detectors Load(string root, int intraOpThreads = 2)
    {
        var modelsConfigPath = Path.Combine(root, "models.json");
        if (!File.Exists(modelsConfigPath))
        {
            throw new InvalidDataException("Missing models.json");
        }

        var modelsConfig = JsonSerializer.Deserialize(File.ReadAllText(modelsConfigPath), AppJsonContext.Default.ModelsConfig)
            ?? throw new InvalidDataException("Invalid models.json");
        modelsConfig.Validate();
        AppLog.Debug($"Models configuration: {modelsConfigPath}");

        var modelDirectory = modelsConfig.ResolveDirectory(root);
        Directory.CreateDirectory(modelDirectory);
        AppLog.Debug($"Model directory: {modelDirectory}");

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(modelsConfig.DownloadTimeoutMinutes) };
        var faceModels = PrepareModels(modelsConfig.Face, "face").GetAwaiter().GetResult();
        var plateModels = PrepareModels(modelsConfig.Plate, "plate").GetAwaiter().GetResult();
        AppLog.Debug($"Prepared models: {faceModels.Count} face, {plateModels.Count} plate");
        return new Detectors(faceModels, plateModels, intraOpThreads);

        async Task<List<string>> PrepareModels(List<ModelSettings> candidates, string kind)
        {
            var ready = new List<string>();

            foreach (var model in candidates)
            {
                var path = Path.Combine(modelDirectory, model.File);
                AppLog.Debug($"Preparing {kind} model {model.File} at {path}");

                try
                {
                    await Download(client, model, path);
                    ready.Add(path);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    AppLog.Error($"Could not prepare {kind} model {model.File}", exception);
                }
            }

            if (ready.Count == 0)
            {
                throw new InvalidDataException($"No usable {kind} model in models.json");
            }

            return ready;
        }
    }

    static async Task Download(HttpClient client, ModelSettings model, string path)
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

        AppLog.Debug($"Verified checksum for {model.File}");
    }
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
