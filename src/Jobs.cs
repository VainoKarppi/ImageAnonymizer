using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;

sealed record JobAcceptedResponse(string id, string status, int total, string status_url);

sealed record JobItemResponse(
    int index,
    string name,
    string status,
    int? faces,
    int? plates,
    int? width,
    int? height,
    string? result_url,
    string? error);

sealed record JobResponse(
    string id,
    string status,
    int total,
    int completed,
    int failed,
    string created_at,
    string? started_at,
    string? completed_at,
    List<JobItemResponse> items);

enum JobResultState
{
    Found,
    JobNotFound,
    ItemNotFound,
    NotReady
}

// In-memory async job store. Uploaded bytes are released as soon as an item is
// processed, and completed jobs expire after the configured retention period.
sealed class JobManager : IDisposable
{
    public const int MaxActiveJobs = 256;

    sealed class JobItem
    {
        public required int Index { get; init; }
        public required string Name { get; init; }
        public required byte[] Data { get; set; }
        public string Status { get; set; } = "queued";
        public ProcessResult? Result { get; set; }
        public string? Error { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
    }

    sealed class Job
    {
        public object Sync { get; } = new();
        public required string Id { get; init; }
        public required ProcessOptions Options { get; init; }
        public required List<JobItem> Items { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
        public string Status { get; set; } = "queued";
    }

    private readonly ConcurrentDictionary<string, Job> jobs = new(StringComparer.Ordinal);
    private readonly ProcessingHub hub;
    private readonly TimeSpan retention;
    private readonly Timer timer;
    private int activeJobs;
    private bool disposed;

    public JobManager(ProcessingHub hub, TimeSpan retention)
    {
        this.hub = hub;
        this.retention = retention;
        timer = new Timer(_ => Purge(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public string? Submit(ProcessOptions options, IReadOnlyList<(string Name, byte[] Data)> files)
    {
        if (Volatile.Read(ref activeJobs) >= MaxActiveJobs) return null;

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString("N");
        var job = new Job
        {
            Id = id,
            Options = options,
            CreatedAt = now,
            Items = files.Select((file, index) => new JobItem
            {
                Index = index,
                Name = file.Name,
                Data = file.Data
            }).ToList()
        };

        if (!jobs.TryAdd(id, job)) return null;
        Interlocked.Increment(ref activeJobs);

        foreach (var item in job.Items)
        {
            var captured = item;
            _ = Task.Run(() => ProcessItemAsync(job, captured));
        }

        return id;
    }

    private async Task ProcessItemAsync(Job job, JobItem item)
    {
        var data = item.Data;
        item.Data = [];

        lock (job.Sync)
        {
            item.Status = "processing";
            item.StartedAt = DateTimeOffset.UtcNow;
            if (job.StartedAt is null)
            {
                job.StartedAt = item.StartedAt;
                job.Status = "processing";
            }
        }

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var result = await hub.ProcessAsync(stream, job.Options, item.Name).ConfigureAwait(false);
            lock (job.Sync)
            {
                item.Result = result;
                item.Status = "completed";
                item.CompletedAt = DateTimeOffset.UtcNow;
            }
        }
        catch (InvalidDataException error)
        {
            AppLog.Error($"Job {job.Id} item {item.Index} invalid image", error);
            lock (job.Sync)
            {
                item.Status = "failed";
                item.Error = "Invalid image or model output";
                item.CompletedAt = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception error)
        {
            AppLog.Error($"Job {job.Id} item {item.Index} failed", error);
            lock (job.Sync)
            {
                item.Status = "failed";
                item.Error = "Image processing failed";
                item.CompletedAt = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            var finished = false;
            lock (job.Sync)
            {
                if (job.CompletedAt is null && job.Items.TrueForAll(value => value.CompletedAt is not null))
                {
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    var failed = job.Items.Count(value => value.Status == "failed");
                    job.Status = failed == 0 ? "completed" : failed == job.Items.Count ? "failed" : "partial";
                    finished = true;
                }
            }

            if (finished) Interlocked.Decrement(ref activeJobs);
        }
    }

    public JobResponse? Get(string id)
    {
        if (!jobs.TryGetValue(id, out var job)) return null;

        lock (job.Sync)
        {
            return new JobResponse(
                job.Id,
                job.Status,
                job.Items.Count,
                job.Items.Count(item => item.Status == "completed"),
                job.Items.Count(item => item.Status == "failed"),
                job.CreatedAt.ToString("O"),
                job.StartedAt?.ToString("O"),
                job.CompletedAt?.ToString("O"),
                job.Items.Select(item => new JobItemResponse(
                    item.Index,
                    item.Name,
                    item.Status,
                    item.Result?.Faces,
                    item.Result?.Plates,
                    item.Result?.Width,
                    item.Result?.Height,
                    item.Status == "completed" ? $"/jobs/{job.Id}/items/{item.Index}/result" : null,
                    item.Error)).ToList());
        }
    }

    public JobResultState GetResult(string id, int index, out byte[]? output, out ProcessResult? result)
    {
        output = null;
        result = null;
        if (!jobs.TryGetValue(id, out var job)) return JobResultState.JobNotFound;

        lock (job.Sync)
        {
            if (index < 0 || index >= job.Items.Count) return JobResultState.ItemNotFound;
            var item = job.Items[index];
            if (item.Status != "completed" || item.Result is null) return JobResultState.NotReady;
            output = item.Result.Output;
            result = item.Result;
            return JobResultState.Found;
        }
    }

    private void Purge()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in jobs)
        {
            var job = pair.Value;
            lock (job.Sync)
            {
                if (job.CompletedAt is { } completed && now - completed >= retention)
                {
                    jobs.TryRemove(pair.Key, out _);
                }
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Dispose();
        jobs.Clear();
    }
}

static class JobEndpoints
{
    public static void MapJobs(this WebApplication app, JobManager jobs, Settings settings, long limit)
    {
        app.MapPost("/jobs", async (
            HttpContext context,
            [FromQuery] string mode = "blur",
            [FromQuery] float? face_confidence = null,
            [FromQuery] bool faces = true,
            [FromQuery] bool plates = false,
            [FromQuery] int? max_resolution = null,
            [FromQuery] float? plate_confidence = null,
            [FromQuery] string? output_format = null) =>
        {
            if (!AppEndpoints.TryBuildOptions(
                    settings, mode, face_confidence, faces, plates, max_resolution, plate_confidence, output_format, out var options))
            {
                return AppEndpoints.ErrorResult("Invalid detection options", 422);
            }

            if (!context.Request.HasFormContentType)
            {
                return AppEndpoints.ErrorResult("Expected multipart/form-data", 400);
            }

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var files = form.Files.GetFiles("file");
            if (files.Count == 0)
            {
                return AppEndpoints.ErrorResult("No files uploaded", 400);
            }

            var uploads = new List<(string Name, byte[] Data)>(files.Count);
            foreach (var file in files)
            {
                if (file.Length > limit)
                {
                    return AppEndpoints.ErrorResult("Upload too large", 413);
                }

                using var memory = new MemoryStream((int)Math.Min(file.Length, int.MaxValue));
                await using (var stream = file.OpenReadStream())
                {
                    await stream.CopyToAsync(memory, context.RequestAborted);
                }

                uploads.Add((file.FileName, memory.ToArray()));
            }

            var id = jobs.Submit(options, uploads);
            if (id is null)
            {
                context.Response.Headers["Retry-After"] = "5";
                return AppEndpoints.ErrorResult("Job queue is full", 503);
            }

            context.Response.Headers["Location"] = $"/jobs/{id}";
            AppLog.Debug($"Queued job {id} with {uploads.Count} file(s)");
            return Results.Json(
                new JobAcceptedResponse(id, "queued", uploads.Count, $"/jobs/{id}"),
                AppJsonContext.Default.JobAcceptedResponse,
                statusCode: 202);
        }).DisableAntiforgery();

        app.MapGet("/jobs/{id}", (string id) =>
        {
            var response = jobs.Get(id);
            return response is null
                ? AppEndpoints.ErrorResult("Job not found", 404)
                : Results.Json(response, AppJsonContext.Default.JobResponse);
        });

        app.MapGet("/jobs/{id}/items/{index:int}/result", (string id, int index, HttpContext context) =>
        {
            return jobs.GetResult(id, index, out var output, out var result) switch
            {
                JobResultState.Found => WriteResult(context, output!, result!),
                JobResultState.JobNotFound => AppEndpoints.ErrorResult("Job not found", 404),
                JobResultState.ItemNotFound => AppEndpoints.ErrorResult("Job item not found", 404),
                _ => AppEndpoints.ErrorResult("Job item is not ready", 409)
            };
        });
    }

    private static IResult WriteResult(HttpContext context, byte[] output, ProcessResult result)
    {
        context.Response.Headers["X-Faces-Detected"] = result.Faces.ToString();
        context.Response.Headers["X-Plates-Detected"] = result.Plates.ToString();
        context.Response.Headers["X-Output-Width"] = result.Width.ToString();
        context.Response.Headers["X-Output-Height"] = result.Height.ToString();
        context.Response.Headers["X-Masks"] = AppEndpoints.MasksHeader(result);
        context.Response.Headers["Cache-Control"] = "no-store";
        return Results.File(output, ImageProcessing.OutputContentType(result.OutputFormat));
    }
}
