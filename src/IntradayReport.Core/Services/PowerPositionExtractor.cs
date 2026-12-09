using Microsoft.Extensions.Logging;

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

    public Task RunAsync(CancellationToken ct)
        => throw new NotImplementedException();
}