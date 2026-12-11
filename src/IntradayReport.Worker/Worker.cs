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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Worker started. IntervalMinutes={IntervalMinutes}",
            options.IntervalMinutes);

        // #6: timer creado ANTES de la primera ejecución.
        using var timer = new PeriodicTimer(
            TimeSpan.FromMinutes(options.IntervalMinutes), timeProvider);

        var running = new List<Task>();
        try
        {
            do
            {
                running.RemoveAll(t => t.IsCompleted);

                var scheduledAt = timeProvider.GetLocalNow();
                running.Add(Task.Run(
                    () => RunUntilSuccessAsync(scheduledAt, stoppingToken),
                    CancellationToken.None));
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await Task.WhenAll(running);
        logger.LogInformation("Worker stopped.");
    }

    private async Task RunUntilSuccessAsync(DateTimeOffset scheduledAt, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await extractor.RunAsync(scheduledAt, ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Único log de error del fallo (#15).
                logger.LogError(ex,
                    "Extract scheduled at {ScheduledAt} failed; retrying in {Delay}.",
                    scheduledAt, RetryDelay);
                try { await Task.Delay(RetryDelay, timeProvider, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}