using SkiaSharp;

sealed record ProcessOptions(
    bool Faces,
    bool Plates,
    float FaceConfidence,
    float PlateConfidence,
    int MaxResolution,
    string Mode);

sealed record ProcessResult(int Faces, int Plates, int Width, int Height, byte[] Png);

static class ImageProcessing
{
    public const long MaxPixels = 24_000_000;

    public static bool IsValidMode(string? mode) => mode is "blur" or "pixelate" or "solid";

    public static ProcessResult Process(Stream stream, Detectors detectors, ProcessOptions options, string name)
    {
        using var codec = SKCodec.Create(stream);

        if (codec is null
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels
            || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
        {
            throw new InvalidDataException("Unsupported image or exceeds 24 megapixels");
        }

        AppLog.Debug($"Decoded {name}: {codec.Info.Width}x{codec.Info.Height} ({codec.EncodedFormat})");
        using var image = ImageOps.Decode(codec);
        List<Box> faceBoxes = options.Faces ? detectors.Faces(image, options.FaceConfidence) : [];
        // The API uses a 0.1–1 plate scale; the plate model threshold is 10× lower.
        List<Box> plateBoxes = options.Plates ? detectors.Plates(image, options.PlateConfidence / 10f) : [];
        AppLog.Debug($"Detections for {name}: faces={faceBoxes.Count}, plates={plateBoxes.Count}");

        foreach (var box in faceBoxes)
        {
            Detectors.Mask(image, box, .25f, options.Mode);
        }

        foreach (var box in plateBoxes)
        {
            Detectors.Mask(image, box, .15f, options.Mode);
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
        using var output = clean.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidDataException("PNG encoding failed");

        AppLog.Debug($"Output for {name}: {clean.Width}x{clean.Height}, {output.Size} bytes");
        return new ProcessResult(faceBoxes.Count, plateBoxes.Count, clean.Width, clean.Height, output.ToArray());
    }
}
