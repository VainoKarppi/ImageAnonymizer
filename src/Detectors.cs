using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

record Box(float X, float Y, float W, float H, float Score);

sealed class Detectors : IDisposable
{
    private readonly ModelPool face;
    private readonly ModelPool plate;

    public Detectors(IReadOnlyList<string> faceModels, IReadOnlyList<string> plateModels, int intraOpThreads = 2)
    {
        face = new ModelPool("face", faceModels, intraOpThreads);
        plate = new ModelPool("plate", plateModels, intraOpThreads);
    }

    public void Dispose()
    {
        face.Dispose();
        plate.Dispose();
    }

    private static DenseTensor<float> Tensor(
        SKBitmap image,
        int width,
        int height,
        int resizedWidth,
        int resizedHeight,
        int left,
        int top,
        bool rgb)
    {
        using var small = ImageOps.Resize(image, resizedWidth, resizedHeight);
        var tensor = new DenseTensor<float>(new[] { 1, 3, height, width });

        if (rgb)
        {
            tensor.Buffer.Span.Fill(114f / 255);
        }

        var pixels = small.Pixels;
        for (int y = 0; y < resizedHeight; y++)
        {
            for (int x = 0; x < resizedWidth; x++)
            {
                var pixel = pixels[y * resizedWidth + x];
                tensor[0, 0, y + top, x + left] = rgb ? pixel.Red / 255f : pixel.Blue;
                tensor[0, 1, y + top, x + left] = rgb ? pixel.Green / 255f : pixel.Green;
                tensor[0, 2, y + top, x + left] = rgb ? pixel.Blue / 255f : pixel.Red;
            }
        }

        return tensor;
    }

    public List<Box> Faces(SKBitmap image, float confidence) =>
        face.Run(session => Faces(session, image, confidence));

    private static List<Box> Faces(InferenceSession session, SKBitmap image, float confidence)
    {
        // YuNet fixed input dimensions if declared, otherwise padded dynamic dimensions.
        var input = session.InputMetadata.First();
        var dimensions = input.Value.Dimensions;
        var scale = Math.Min(1, 1280.0 / Math.Max(image.Width, image.Height));

        int width = dimensions[3] > 0
            ? dimensions[3]
            : Math.Max(32, (int)Math.Ceiling(image.Width * scale / 32) * 32);
        int height = dimensions[2] > 0
            ? dimensions[2]
            : Math.Max(32, (int)Math.Ceiling(image.Height * scale / 32) * 32);

        scale = Math.Min(width / (double)image.Width, height / (double)image.Height);
        int resizedWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
        int resizedHeight = Math.Max(1, (int)Math.Round(image.Height * scale));

        using var output = session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(
                input.Key,
                Tensor(image, width, height, resizedWidth, resizedHeight, 0, 0, false))
        });

        var data = output.ToDictionary(
            value => value.Name,
            value => value.AsTensor<float>().ToArray());
        var boxes = new List<Box>();

        foreach (int stride in new[] { 8, 16, 32 })
        {
            var classifications = data[$"cls_{stride}"];
            var objectness = data[$"obj_{stride}"];
            var boundingBoxes = data[$"bbox_{stride}"];
            int columns = width / stride;
            int rows = height / stride;

            if (classifications.Length != columns * rows
                || objectness.Length != classifications.Length
                || boundingBoxes.Length != classifications.Length * 4)
            {
                throw new InvalidDataException("Unexpected YuNet output shape");
            }

            for (int i = 0; i < classifications.Length; i++)
            {
                float score = MathF.Sqrt(
                    Math.Clamp(classifications[i], 0, 1)
                    * Math.Clamp(objectness[i], 0, 1));

                if (score < confidence || !float.IsFinite(score))
                {
                    continue;
                }

                int index = i * 4;
                float centerX = (i % columns + boundingBoxes[index]) * stride;
                float centerY = (i / columns + boundingBoxes[index + 1]) * stride;
                float boxWidth = MathF.Exp(boundingBoxes[index + 2]) * stride;
                float boxHeight = MathF.Exp(boundingBoxes[index + 3]) * stride;

                Add(
                    boxes,
                    (centerX - boxWidth / 2) * image.Width / resizedWidth,
                    (centerY - boxHeight / 2) * image.Height / resizedHeight,
                    boxWidth * image.Width / resizedWidth,
                    boxHeight * image.Height / resizedHeight,
                    score,
                    image);
            }
        }

        return Nms(boxes, .3f);
    }

    public List<Box> Plates(SKBitmap image, float confidence) =>
        plate.Run(session => Plates(session, image, confidence));

    private static List<Box> Plates(InferenceSession session, SKBitmap image, float confidence)
    {
        using var output = session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(
                "pixel_values",
                Tensor(image, 640, 640, 640, 640, 0, 0, true))
        });

        var logits = output.Single(value => value.Name == "logits").AsTensor<float>();
        var coordinates = output.Single(value => value.Name == "pred_boxes").AsTensor<float>();

        if (!logits.Dimensions.ToArray().SequenceEqual(new[] { 1, 300, 1 })
            || !coordinates.Dimensions.ToArray().SequenceEqual(new[] { 1, 300, 4 }))
        {
            throw new InvalidDataException("Unexpected RT-DETR output shape");
        }

        var boxes = new List<Box>();
        for (int i = 0; i < 300; i++)
        {
            float score = 1 / (1 + MathF.Exp(-logits[0, i, 0]));
            if (!float.IsFinite(score) || score < confidence)
            {
                continue;
            }

            float boxWidth = coordinates[0, i, 2] * image.Width;
            float boxHeight = coordinates[0, i, 3] * image.Height;
            Add(
                boxes,
                coordinates[0, i, 0] * image.Width - boxWidth / 2,
                coordinates[0, i, 1] * image.Height - boxHeight / 2,
                boxWidth,
                boxHeight,
                score,
                image);
        }

        return Nms(boxes, .45f);
    }

    private static void Add(
        List<Box> boxes,
        float x,
        float y,
        float width,
        float height,
        float score,
        SKBitmap image)
    {
        if (!float.IsFinite(x)
            || !float.IsFinite(y)
            || !float.IsFinite(width)
            || !float.IsFinite(height))
        {
            return;
        }

        float right = Math.Clamp(x + width, 0, image.Width);
        float bottom = Math.Clamp(y + height, 0, image.Height);
        x = Math.Clamp(x, 0, image.Width);
        y = Math.Clamp(y, 0, image.Height);

        if (right > x && bottom > y)
        {
            boxes.Add(new Box(x, y, right - x, bottom - y, score));
        }
    }

    private static List<Box> Nms(List<Box> boxes, float threshold)
    {
        var kept = new List<Box>();

        foreach (var box in boxes.OrderByDescending(value => value.Score).Take(5000))
        {
            bool isDistinct = kept.All(accepted =>
            {
                float overlapWidth = Math.Max(
                    0,
                    Math.Min(accepted.X + accepted.W, box.X + box.W)
                    - Math.Max(accepted.X, box.X));
                float overlapHeight = Math.Max(
                    0,
                    Math.Min(accepted.Y + accepted.H, box.Y + box.H)
                    - Math.Max(accepted.Y, box.Y));
                float intersection = overlapWidth * overlapHeight;
                float union = accepted.W * accepted.H + box.W * box.H - intersection;

                return intersection / union <= threshold;
            });

            if (isDistinct)
            {
                kept.Add(box);
            }
        }

        return kept;
    }

    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Nearest, SKMipmapMode.None);

    public static void Mask(SKBitmap image, Box box, float padding, string mode)
    {
        int x = Math.Max(0, (int)Math.Floor(box.X - box.W * padding));
        int y = Math.Max(0, (int)Math.Floor(box.Y - box.H * padding));
        int right = Math.Min(image.Width, (int)Math.Ceiling(box.X + box.W * (1 + padding)));
        int bottom = Math.Min(image.Height, (int)Math.Ceiling(box.Y + box.H * (1 + padding)));
        int width = right - x;
        int height = bottom - y;

        if (width <= 0 || height <= 0)
        {
            return;
        }

        var rect = new SKRect(x, y, right, bottom);
        using var canvas = new SKCanvas(image);
        using var paint = new SKPaint { Color = SKColors.Black };

        if (mode == "solid")
        {
            canvas.DrawRect(rect, paint);
            return;
        }

        using var region = new SKBitmap(width, height);
        using (var regionCanvas = new SKCanvas(region))
        {
            regionCanvas.DrawBitmap(image, rect, new SKRect(0, 0, width, height), Sampling);
        }

        if (mode == "pixelate")
        {
            using var tiny = ImageOps.Resize(region, Math.Min(6, width), Math.Min(6, height));
            canvas.DrawBitmap(tiny, rect, Sampling, paint);
        }
        else
        {
            using var filter = SKImageFilter.CreateBlur(
                Math.Max(2, Math.Max(width, height) / 9f),
                Math.Max(2, Math.Max(width, height) / 9f),
                SKShaderTileMode.Clamp);

            paint.ImageFilter = filter;
            canvas.Save();
            canvas.ClipRect(rect);
            canvas.DrawBitmap(region, x, y, Sampling, paint);
            canvas.Restore();
        }
    }
}

sealed class ModelPool : IDisposable
{
    private readonly string kind;
    private readonly object sync = new();
    private readonly List<(string Path, InferenceSession Session)> models = [];
    private readonly List<InferenceSession> retired = [];
    private bool disposed;

    public ModelPool(string kind, IReadOnlyList<string> paths, int intraOpThreads)
    {
        this.kind = kind;
        using var options = new Microsoft.ML.OnnxRuntime.SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, intraOpThreads),
            InterOpNumThreads = 1
        };

        foreach (var path in paths)
        {
            try
            {
                models.Add((path, new InferenceSession(path, options)));
                AppLog.Debug($"Loaded {kind} model {path}");
            }
            catch (Exception exception)
            {
                AppLog.Error($"Skipping {kind} model {path}", exception);
            }
        }

        if (models.Count == 0)
        {
            throw new InvalidDataException($"No usable {kind} model");
        }
    }

    // InferenceSession.Run is thread-safe, so concurrent images share one session.
    public T Run<T>(Func<InferenceSession, T> run)
    {
        Exception? lastError = null;

        while (true)
        {
            (string Path, InferenceSession Session) model;
            lock (sync)
            {
                if (models.Count == 0) break;
                model = models[0];
            }

            try
            {
                return run(model.Session);
            }
            catch (Exception exception)
            {
                lastError = exception;
                AppLog.Error($"Detector {kind} model {model.Path} failed; trying next model", exception);
                lock (sync)
                {
                    if (models.Count > 0 && ReferenceEquals(models[0].Session, model.Session))
                    {
                        // Keep the failed session alive until shutdown: other workers may still use it.
                        models.RemoveAt(0);
                        retired.Add(model.Session);
                    }
                }
            }
        }

        throw new InvalidOperationException($"All {kind} models failed", lastError);
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            foreach (var model in models) model.Session.Dispose();
            foreach (var session in retired) session.Dispose();
            models.Clear();
            retired.Clear();
        }
    }
}
