static class BatchRunner
{
    static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    public static int Run(string root, CliOptions cli)
    {
        var settings = StartupSettings.LoadSettings(root, interactive: false, cli);
        if (!settings.Faces && !settings.Plates)
        {
            Console.Error.WriteLine("At least one of faces or plates must be enabled.");
            return 1;
        }

        var input = Path.GetFullPath(cli.Input!);
        var rawOutput = cli.Output!;
        var outputIsDirectory = rawOutput.EndsWith('/') || rawOutput.EndsWith('\\') || !Path.HasExtension(rawOutput);
        var output = Path.GetFullPath(rawOutput);

        if (!File.Exists(input) && !Directory.Exists(input))
        {
            Console.Error.WriteLine($"Input path not found: {input}");
            return 1;
        }

        AppLog.Debug($"Batch conversion: input={input}, output={output}, mode={cli.Mode ?? "blur"}");
        using var detectors = ModelLoader.Load(root);
        var options = new ProcessOptions(
            settings.Faces,
            settings.Plates,
            settings.FaceConfidence,
            settings.PlateConfidence,
            settings.MaxResolution,
            cli.Mode ?? "blur");

        return File.Exists(input)
            ? ProcessSingle(input, output, outputIsDirectory, detectors, options)
            : ProcessDirectory(input, output, detectors, options);
    }

    static int ProcessSingle(string input, string output, bool outputIsDirectory, Detectors detectors, ProcessOptions options)
    {
        var target = outputIsDirectory || Directory.Exists(output)
            ? Path.Combine(output, OutputName(input))
            : output;

        if (string.Equals(Path.GetFullPath(target), input, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Output file must differ from the input file.");
            return 1;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? ".");
            using var stream = File.OpenRead(input);
            var result = ImageProcessing.Process(stream, detectors, options, Path.GetFileName(input));
            File.WriteAllBytes(target, result.Png);
            Console.WriteLine($"Wrote {target} ({result.Faces} faces, {result.Plates} plates, {result.Width}x{result.Height})");
            return 0;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AppLog.Error($"Failed {input}", exception);
            return 1;
        }
    }

    static int ProcessDirectory(string input, string output, Detectors detectors, ProcessOptions options)
    {
        if (File.Exists(output))
        {
            Console.Error.WriteLine($"Output path must be a directory for folder input: {output}");
            return 1;
        }

        var files = Directory.EnumerateFiles(input, "*", SearchOption.TopDirectoryOnly)
            .Where(file => ImageExtensions.Contains(Path.GetExtension(file)))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
        {
            Console.Error.WriteLine($"No supported images found in {input}");
            return 1;
        }

        var targets = files.Select(file => (Source: file, Target: Path.Combine(output, OutputName(file)))).ToList();
        var duplicates = targets
            .GroupBy(pair => pair.Target, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        if (duplicates.Count > 0)
        {
            Console.Error.WriteLine("Multiple input files map to the same output PNG: " + string.Join(", ", duplicates));
            return 1;
        }

        Directory.CreateDirectory(output);
        var succeeded = 0;
        var failed = 0;
        foreach (var (source, target) in targets)
        {
            try
            {
                using var stream = File.OpenRead(source);
                var result = ImageProcessing.Process(stream, detectors, options, Path.GetFileName(source));
                File.WriteAllBytes(target, result.Png);
                AppLog.Debug($"Wrote {target}: faces={result.Faces}, plates={result.Plates}, {result.Width}x{result.Height}");
                succeeded++;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                AppLog.Error($"Failed {source}", exception);
                failed++;
            }
        }

        Console.WriteLine($"Processed {succeeded}/{files.Count} image(s) to {output}");
        return failed == 0 ? 0 : 1;
    }

    static string OutputName(string input) => Path.GetFileNameWithoutExtension(input) + "-blurred.png";
}
