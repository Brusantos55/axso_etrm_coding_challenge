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
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PowerPositionExtractor> _logger;

    public PowerPositionExtractor(
        ITradeService tradeService,
        PowerPositionAggregator aggregator,
        ICsvWriter csvWriter,
        TimeProvider timeProvider,
        ILogger<PowerPositionExtractor> logger)
    {
        _tradeService = tradeService;
        _aggregator = aggregator;
        _csvWriter = csvWriter;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["ExtractId"] = Guid.NewGuid()
        });

        var localNow    = _timeProvider.GetLocalNow();
        var electricDay = DateOnly.FromDateTime(localNow.AddHours(1).DateTime);
        var tradeDate   = electricDay.AddDays(1);

        try
        {
            _logger.LogInformation("Extracting power position for trade date {TradeDate}", tradeDate);

            var trades = await _tradeService.GetTradesAsync(tradeDate, ct);
            var volumes = _aggregator.Aggregate(trades, tradeDate);
            var path = _csvWriter.Write(volumes);

            _logger.LogInformation(
                "Extracted power position for trade date {TradeDate}: {TradeCount} trades, {RowCount} rows, CSV path {CsvPath}",
                tradeDate,
                trades.Count(),
                volumes.Count,
                path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract power position for trade date {TradeDate}", tradeDate);
            throw;
        }
    }
}