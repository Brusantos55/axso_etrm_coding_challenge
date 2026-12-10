namespace IntradayReport.Worker;

using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;

/// <summary>
/// BackgroundService que ejecuta el extractor de PowerPosition:
///   1) una vez inmediatamente al arrancar, y
///   2) cada X minutos mediante un PeriodicTimer.
/// Cada ejecución va envuelta en try/catch para que un fallo de negocio
/// no mate el worker; se loguea y se espera al siguiente tick.
/// </summary>
public sealed class Worker(
    PowerPositionExtractor extractor,
    ExtractOptions options,
    ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Log de arranque con el intervalo configurado.
        logger.LogInformation(
            "Worker iniciado. Intervalo de extracción: {IntervalMinutes} min.",
            options.IntervalMinutes);

        // 1) Ejecución inmediata al arrancar (no esperamos al primer tick).
        await RunExtractAsync(stoppingToken);

        // 2) Bucle periódico. WaitForNextTickAsync devuelve false al cancelar
        //    (o lanza OCE con stoppingToken), por lo que salimos limpio.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.IntervalMinutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunExtractAsync(stoppingToken);
        }
    }

    /// <summary>
    /// Ejecuta un extract. Nunca relanza: cualquier excepción de negocio se
    /// registra como error y el bucle continúa. La cancelación por cierre
    /// del host se ignora silenciosamente (cierre limpio).
    /// </summary>
    private async Task RunExtractAsync(CancellationToken ct)
    {
        try
        {
            await extractor.RunAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cierre limpio por stoppingToken: no es un error.
        }
        catch (Exception ex)
        {
            // Un fallo puntual no debe tumbar el worker: se reintenta en el siguiente tick.
            logger.LogError(ex, "Extract falló; se reintentará en el siguiente tick.");
        }
    }
}