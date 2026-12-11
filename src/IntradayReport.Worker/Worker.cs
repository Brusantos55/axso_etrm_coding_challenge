using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;

namespace IntradayReport.Worker;

public sealed class Worker(
    PowerPositionExtractor extractor,
    ExtractOptions options,
    TimeProvider timeProvider,
    ILogger<Worker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);
    private const int MaxConcurrent = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Worker started. IntervalMinutes={IntervalMinutes}, MaxConcurrent={MaxConcurrent}",
            options.IntervalMinutes, MaxConcurrent);

        using var timer = new PeriodicTimer(
            TimeSpan.FromMinutes(options.IntervalMinutes), timeProvider);

        var running = new List<(string ExtractId, Task Task)>();
        try
        {
            do
            {
                running.RemoveAll(t => t.Task.IsCompleted);

                if (running.Count >= MaxConcurrent)
                {
                    logger.LogWarning(
                        "Skipping tick at {Now}: {Count} extractions still in progress (max {Max}).",
                        timeProvider.GetLocalNow(), running.Count, MaxConcurrent);
                    continue;
                }

                var scheduledAt = timeProvider.GetLocalNow();
                var extractId   = Guid.NewGuid().ToString("N")[..8];
                running.Add((extractId, Task.Run(
                    () => RunUntilSuccessAsync(extractId, scheduledAt, stoppingToken),
                    CancellationToken.None)));
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        // req. 2: un warning por cada extracción aún pendiente al parar el servicio.
        foreach (var (id, task) in running.Where(r => !r.Task.IsCompleted))
            logger.LogWarning("Extraction {ExtractId} abandoned at shutdown.", id);

        await Task.WhenAll(running.Select(r => r.Task));
        logger.LogInformation("Worker stopped.");
    }

    private async Task RunUntilSuccessAsync(
        string extractId, DateTimeOffset scheduledAt, CancellationToken ct)
    {
        // req. 1: scope que engloba reintentos y errores; ScheduledAt correlaciona.
        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["ExtractId"]   = extractId,
            ["ScheduledAt"] = scheduledAt
        });

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await extractor.RunAsync(scheduledAt, ct, extractId);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "Extract scheduled at {ScheduledAt} failed; retrying in {Delay}.",
                    scheduledAt, RetryDelay);
                try { await Task.Delay(RetryDelay, timeProvider, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}