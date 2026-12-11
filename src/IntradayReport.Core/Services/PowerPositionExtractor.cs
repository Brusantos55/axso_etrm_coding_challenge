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

    public async Task RunAsync(DateTimeOffset extractTime, CancellationToken ct)
    {
        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["ExtractId"] = Guid.NewGuid()
        });

        var electricDay = DateOnly.FromDateTime(extractTime.AddHours(1).DateTime);
        var tradeDate   = electricDay.AddDays(1);

        _logger.LogInformation(
            "Extract starting. ExtractTime={ExtractTime:O}, ElectricDay={ElectricDay}, TradeDate={TradeDate}",
            extractTime, electricDay, tradeDate);

        var trades = (await _tradeService.GetTradesAsync(tradeDate, ct)).ToList(); // #8
        var volumes = _aggregator.Aggregate(trades, tradeDate);

        // #9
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