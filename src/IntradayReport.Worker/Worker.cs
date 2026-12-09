namespace IntradayReport.Worker;

using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;

// public class Worker(ILogger<Worker> logger) : BackgroundService
// {
//     protected override async Task ExecuteAsync(CancellationToken stoppingToken)
//     {
//         while (!stoppingToken.IsCancellationRequested)
//         {
//             if (logger.IsEnabled(LogLevel.Information))
//             {
//                 logger.LogInformation("Worker running at: {time}", DateTimeOffset.Now);
//             }
//             await Task.Delay(1000, stoppingToken);
//         }
//     }
// }

public sealed class Worker : BackgroundService
{
    private readonly ExtractOptions _options;
    private readonly PowerPositionExtractor _extractor;
    private readonly ILogger<Worker> _logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 1. Ejecución inmediata al arrancar (requisito 8)
        await RunExtractAsync(stoppingToken);

        // 2. Bucle con PeriodicTimer
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_options.IntervalMinutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunExtractAsync(stoppingToken);
        }
    }

    private async Task RunExtractAsync(CancellationToken ct)
    {
        try { await _extractor.RunAsync(ct); }
        catch (Exception ex) { _logger.LogError(ex, "Extract falló; se reintentará en el siguiente tick."); }
        // Nota: NO relanzar → el worker no debe morir por un extract fallido (requisito 7)
    }
}