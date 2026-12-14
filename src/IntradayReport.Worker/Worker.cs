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

        var running = new List<Task>();
        try
        {
            do
            {
                running.RemoveAll(t => t.IsCompleted);

                if (running.Count >= MaxConcurrent)
                {
                    logger.LogWarning(
                        "Extraction for slot {Slot} LOST: backlog full ({Count}/{Max}).",
                        timeProvider.GetLocalNow(), running.Count, MaxConcurrent);
                    continue;
                }

                var scheduledAt = timeProvider.GetLocalNow();
                var extractId   = Guid.NewGuid().ToString("N")[..8];
                running.Add(Task.Run(
                    () => RunUntilSuccessAsync(extractId, scheduledAt, stoppingToken),
                    CancellationToken.None));
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await Task.WhenAll(running);
        logger.LogInformation("Worker stopped.");
    }

    private async Task RunUntilSuccessAsync(
        string extractId, DateTimeOffset scheduledAt, CancellationToken ct)
    {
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
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "Extract scheduled at {ScheduledAt} failed; retrying in {Delay}.",
                    scheduledAt, RetryDelay);
                try { await Task.Delay(RetryDelay, timeProvider, ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        logger.LogWarning(
            "Extraction abandoned at shutdown; no CSV written for {ScheduledAt}.",
            scheduledAt);
    }
}