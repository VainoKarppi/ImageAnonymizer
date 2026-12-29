using SkiaSharp;

sealed record ProcessOptions(
    bool Faces,
    bool Plates,
    float FaceConfidence,
    float PlateConfidence,
    int MaxResolution,
    string Mode,
    string OutputFormat = "png");

sealed record MaskRect(int X, int Y, int W, int H);

sealed record ProcessResult(
    int Faces,
    int Plates,
    int Width,
    int Height,
    byte[] Output,
    MaskRect[] Masks,
    string OutputFormat);

static class ImageProcessing
{
    public const long MaxPixels = 24_000_000;
    public static readonly string[] OutputFormats = ["png", "jpeg", "webp"];

    public static bool IsValidMode(string? mode) => mode is "blur" or "pixelate" or "solid";

    public static bool IsValidOutputFormat(string? format) =>
        format is not null && Array.IndexOf(OutputFormats, format) >= 0;

    public static string OutputContentType(string format) => format switch
    {
        "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        _ => "image/png"
    };

    public static string OutputExtension(string format) => format switch
    {
        "jpeg" => ".jpg",
        "webp" => ".webp",
        _ => ".png"
    };

    public static ProcessResult Process(Stream stream, Detectors detectors, ProcessOptions options, string name)
    {
        using var image = ImageOps.Decode(stream, name);
        List<Box> faceBoxes = options.Faces ? detectors.Faces(image, options.FaceConfidence) : [];
        // The API uses a 0.1–1 plate scale; the plate model threshold is 10× lower.
        List<Box> plateBoxes = options.Plates ? detectors.Plates(image, options.PlateConfidence / 10f) : [];
        AppLog.Debug($"Detections for {name}: faces={faceBoxes.Count}, plates={plateBoxes.Count}");

        var masks = new List<MaskRect>();
        foreach (var box in faceBoxes)
        {
            Detectors.Mask(image, box, .25f, options.Mode);
            masks.Add(PaddedRect(box, .25f, image.Width, image.Height));
        }

        foreach (var box in plateBoxes)
        {
            Detectors.Mask(image, box, .15f, options.Mode);
            masks.Add(PaddedRect(box, .15f, image.Width, image.Height));
        }

        double scale = options.MaxResolution == 0
            ? 1
            : Math.Min(
                1,
                Math.Min(
                    options.MaxResolution / (double)Math.Min(image.Width, image.Height),
                    Math.Round(options.MaxResolution * 16 / 9.0) / Math.Max(image.Width, image.Height)));
        var outputWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
        var outputHeight = Math.Max(1, (int)Math.Round(image.Height * scale));

        using var clean = ImageOps.Resize(image, outputWidth, outputHeight);
        var format = IsValidOutputFormat(options.OutputFormat) ? options.OutputFormat : "png";
        var encodedFormat = format switch
        {
            "jpeg" => SKEncodedImageFormat.Jpeg,
            "webp" => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png
        };
        using var output = clean.Encode(encodedFormat, format == "png" ? 100 : 90)
            ?? throw new InvalidDataException("Image encoding failed");

        var outputMasks = masks
            .Select(mask => ScaleRect(mask, scale, outputWidth, outputHeight))
            .Where(mask => mask.W > 0 && mask.H > 0)
            .ToArray();
        AppLog.Debug($"Output for {name}: {clean.Width}x{clean.Height}, {format}, {output.Size} bytes");
        return new ProcessResult(
            faceBoxes.Count, plateBoxes.Count, clean.Width, clean.Height, output.ToArray(), outputMasks, format);
    }

    private static MaskRect PaddedRect(Box box, float padding, int width, int height)
    {
        int x = Math.Max(0, (int)Math.Floor(box.X - box.W * padding));
        int y = Math.Max(0, (int)Math.Floor(box.Y - box.H * padding));
        int right = Math.Min(width, (int)Math.Ceiling(box.X + box.W * (1 + padding)));
        int bottom = Math.Min(height, (int)Math.Ceiling(box.Y + box.H * (1 + padding)));
        return new MaskRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    private static MaskRect ScaleRect(MaskRect rect, double scale, int width, int height)
    {
        int left = Math.Clamp((int)Math.Floor(rect.X * scale), 0, width);
        int top = Math.Clamp((int)Math.Floor(rect.Y * scale), 0, height);
        int right = Math.Clamp((int)Math.Ceiling((rect.X + rect.W) * scale), 0, width);
        int bottom = Math.Clamp((int)Math.Ceiling((rect.Y + rect.H) * scale), 0, height);
        return new MaskRect(left, top, right - left, bottom - top);
    }
}
