using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Axpo;
using Microsoft.Extensions.Logging;
using IntradayReport.Core.Domain;

namespace IntradayReport.Core.Services;

public sealed class PowerPositionExtractor
{
    private readonly ITradeService _tradeService;
    private readonly PowerPositionAggregator _aggregator;
    private readonly ICsvWriter _csvWriter;
    private readonly ILogger<PowerPositionExtractor> _logger;

    public PowerPositionExtractor(
        ITradeService tradeService,
        PowerPositionAggregator aggregator,
        ICsvWriter csvWriter,
        ILogger<PowerPositionExtractor> logger)
    {
        _tradeService = tradeService;
        _aggregator = aggregator;
        _csvWriter = csvWriter;
        _logger = logger;
    }

    public async Task RunAsync(DateTimeOffset extractTime, CancellationToken ct, string? extractId = null)
    {
        extractId ??= Guid.NewGuid().ToString("N")[..8];

        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["ExtractId"] = extractId
        });

        var electricDay = DateOnly.FromDateTime(extractTime.AddHours(1).DateTime);
        var tradeDate   = electricDay.AddDays(1);

        _logger.LogInformation(
            "Extract starting. ExtractTime={ExtractTime:O}, ElectricDay={ElectricDay}, TradeDate={TradeDate}",
            extractTime, electricDay, tradeDate);

        var trades = (await _tradeService.GetTradesAsync(tradeDate, ct)).ToList();

        IReadOnlyList<HourlyVolume> volumes;
        try
        {
            volumes = _aggregator.Aggregate(trades, tradeDate);
        }
        catch (InvalidOperationException ex)
        {
            // req. 3: 0 trades o periodos fuera de rango quedan explícitos en el log.
            _logger.LogWarning(
                "Aggregator rejected trades for {TradeDate}: {Reason}",
                tradeDate, ex.Message);
            throw;
        }

        var mismatched = trades.Count(t => t.Periods.Length != volumes.Count);
        if (mismatched > 0)
        {
            _logger.LogWarning(
                "{Count}/{Total} trades with Periods.Length != {Expected} rows for {TradeDate}",
                mismatched, trades.Count, volumes.Count, tradeDate);
        }

        var path = _csvWriter.Write(volumes, extractTime);

        _logger.LogInformation(
            "Extract completed. TradeDate={TradeDate}, Trades={TradeCount}, Rows={RowCount}, CsvPath={CsvPath}",
            tradeDate, trades.Count, volumes.Count, path);
    }
}