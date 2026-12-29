using System.Text.Json;

static class SupportedLanguages
{
    static readonly string[] FallbackCodes = ["en", "fi", "de", "fr", "sv", "es"];

    static string[] codes = FallbackCodes;

    public static IReadOnlyList<string> Codes => codes;

    public static string Default { get; private set; } = "en";

    public static byte[] Manifest { get; private set; } = BuildManifest(FallbackCodes);

    public static void Load(string root)
    {
        try
        {
            var directory = Path.Combine(root, "web", "localizations");
            if (!Directory.Exists(directory)) return;

            var found = new List<(int Order, string Code)>();
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                var code = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrWhiteSpace(code)
                    || !code.All(character => char.IsLetterOrDigit(character) || character == '-'))
                {
                    continue;
                }

                var order = int.MaxValue;
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(path));
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("order", out var orderElement)
                        && orderElement.TryGetInt32(out var value))
                    {
                        order = value;
                    }
                }
                catch
                {
                    continue;
                }

                found.Add((order, code));
            }

            if (found.Count == 0) return;

            var ordered = found
                .OrderBy(entry => entry.Code == "en" ? 0 : 1)
                .ThenBy(entry => entry.Order)
                .ThenBy(entry => entry.Code, StringComparer.Ordinal)
                .Select(entry => entry.Code)
                .ToArray();

            codes = ordered;
            Default = codes.Contains("en") ? "en" : codes[0];
            Manifest = BuildManifest(codes);
        }
        catch
        {
            // Keep the built-in fallback languages.
        }
    }

    public static bool IsSupported(string? code) =>
        code is not null && codes.Contains(code.Trim().ToLowerInvariant());

    static byte[] BuildManifest(string[] values)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var value in values) writer.WriteStringValue(value);
            writer.WriteEndArray();
        }
        return stream.ToArray();
    }
}
