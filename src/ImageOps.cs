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

    public static SKBitmap Decode(SKCodec codec)
    {
        var info = codec.Info;
        using var raw = new SKBitmap(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);

        if (codec.GetPixels(raw.Info, raw.GetPixels()) != SKCodecResult.Success)
        {
            throw new InvalidDataException("Invalid image pixels");
        }

        var origin = codec.EncodedOrigin;
        bool swapDimensions = (int)origin >= 5;
        var result = new SKBitmap(
            swapDimensions ? raw.Height : raw.Width,
            swapDimensions ? raw.Width : raw.Height,
            SKColorType.Rgba8888,
            SKAlphaType.Opaque);

        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);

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
