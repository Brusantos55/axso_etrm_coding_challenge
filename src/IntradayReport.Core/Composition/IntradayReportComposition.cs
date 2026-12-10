namespace IntradayReport.Core.Composition;

using Axpo;
using IntradayReport.Core.Services;
using Microsoft.Extensions.Logging;

/// <summary>
/// Composición del grafo de IntradayReport. Es el ÚNICO punto del repo que
/// instancia Axpo.PowerService, de modo que Worker y Console no necesitan
/// referenciar PowerService.dll.
/// </summary>
public static class IntradayReportComposition
{
    public const string DefaultTimeZoneId = "Europe/London";
    public const int DefaultMaxAttempts = 5;

    public static TimeZoneInfo ResolveTimeZone(string timeZoneId = DefaultTimeZoneId)
        => TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    public static ZonedTimeProvider CreateTimeProvider(TimeZoneInfo zone) => new(zone);

    public static PowerPositionAggregator CreateAggregator(TimeZoneInfo zone) => new(zone);

    /// <summary>Crea el ITradeService real; encapsula Axpo.PowerService.</summary>
    public static ITradeService CreateTradeService(int maxAttempts, ILoggerFactory loggerFactory)
        => new TradeService(
            new PowerService(),                  // ← único new PowerService() del repo
            maxAttempts,
            ts => Task.Delay(ts),
            loggerFactory.CreateLogger<TradeService>());

    public static ICsvWriter CreateCsvWriter(
        string outputFolder, TimeProvider timeProvider, ILoggerFactory loggerFactory)
        => new CsvWriter(outputFolder, timeProvider, loggerFactory.CreateLogger<CsvWriter>());

    public static PowerPositionExtractor CreateExtractor(
        ITradeService tradeService,
        PowerPositionAggregator aggregator,
        ICsvWriter csvWriter,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
        => new(tradeService, aggregator, csvWriter, timeProvider,
               loggerFactory.CreateLogger<PowerPositionExtractor>());
}