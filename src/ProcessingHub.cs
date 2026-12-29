// Shared concurrency gate for every image processed by the HTTP host, so /blur
// and /jobs compete for the same bounded worker pool.
sealed class ProcessingHub : IDisposable
{
    private readonly Detectors detectors;
    private readonly SemaphoreSlim gate;

    public ProcessingHub(Detectors detectors, int maxParallelJobs)
    {
        this.detectors = detectors;
        MaxParallelJobs = Math.Max(1, maxParallelJobs);
        gate = new SemaphoreSlim(MaxParallelJobs, MaxParallelJobs);
    }

    public int MaxParallelJobs { get; }

    public async Task<ProcessResult> ProcessAsync(
        Stream stream,
        ProcessOptions options,
        string name,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () => ImageProcessing.Process(stream, detectors, options, name),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}
