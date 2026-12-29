using SkiaSharp;

static class ImageOps
{
    public static SKBitmap Resize(SKBitmap source, int width, int height)
    {
        var result = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(result);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        canvas.DrawBitmap(source, new SKRect(0, 0, width, height), sampling);
        return result;
    }

    public static SKBitmap Decode(Stream stream, string name)
    {
        if (!stream.CanSeek)
        {
            using var buffered = new MemoryStream();
            stream.CopyTo(buffered);
            buffered.Position = 0;
            return Decode(buffered, name);
        }

        Span<byte> header = stackalloc byte[16];
        int read = stream.Read(header);
        stream.Position = 0;
        var head = header[..read];

        if (ImageFormats.LooksLikePdf(head))
        {
            AppLog.Debug($"Decoding PDF {name}");
            return ImageFormatsDecodePdf(stream);
        }
        if (ImageFormats.LooksLikeTiff(head))
        {
            AppLog.Debug($"Decoding TIFF {name}");
            return ImageFormatsDecodeTiff(stream);
        }

        using var codec = SKCodec.Create(stream);
        if (codec is null
            || (long)codec.Info.Width * codec.Info.Height > ImageFormats.MaxPixels
            || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg
                or SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Webp
                or SKEncodedImageFormat.Bmp
                or SKEncodedImageFormat.Avif))
        {
            throw new InvalidDataException("Unsupported image or exceeds 24 megapixels");
        }

        AppLog.Debug($"Decoded {name}: {codec.Info.Width}x{codec.Info.Height} ({codec.EncodedFormat})");
        return Decode(codec);
    }

    private static SKBitmap ImageFormatsDecodePdf(Stream stream) => PdfImageDecoder.Decode(ImageFormats.ReadAll(stream));
    private static SKBitmap ImageFormatsDecodeTiff(Stream stream) => TiffDecoder.Decode(ImageFormats.ReadAll(stream));

    public static SKBitmap Decode(SKCodec codec)
    {
        var info = codec.Info;
        using var raw = new SKBitmap(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);

        if (codec.GetPixels(raw.Info, raw.GetPixels()) != SKCodecResult.Success)
        {
            throw new InvalidDataException("Invalid image pixels");
        }

        return ApplyOrientation(raw, codec.EncodedOrigin, opaque: true, disposeRaw: false);
    }

    public static SKBitmap ApplyOrientation(SKBitmap raw, SKEncodedOrigin origin, bool opaque, bool disposeRaw = false)
    {
        bool swapDimensions = (int)origin >= 5;
        var result = new SKBitmap(
            swapDimensions ? raw.Height : raw.Width,
            swapDimensions ? raw.Width : raw.Height,
            SKColorType.Rgba8888,
            opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);

        using var canvas = new SKCanvas(result);
        if (opaque) canvas.Clear(SKColors.White);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(raw.Width, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(raw.Width, raw.Height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, raw.Height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(raw.Height, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(raw.Height, raw.Width);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, raw.Width);
                canvas.RotateDegrees(-90);
                break;
        }

        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        canvas.DrawBitmap(raw, 0, 0, sampling);
        return result;
    }
}
