using Axpo;
using Microsoft.Extensions.Logging;

namespace IntradayReport.Core.Services;

public sealed class TradeService : ITradeService
{
    private readonly IPowerService _inner;
    private readonly int _maxAttempts;
    private readonly Func<TimeSpan, Task> _delay;
    private readonly ILogger<TradeService> _logger;

    public TradeService(
        IPowerService inner,
        int maxAttempts,
        Func<TimeSpan, Task> delay,
        ILogger<TradeService> logger)
    {
        _inner = inner;
        _maxAttempts = maxAttempts;
        _delay = delay;
        _logger = logger;
    }

    public Task<IEnumerable<PowerTrade>> GetTradesAsync(DateOnly tradeDate, CancellationToken ct)
        => throw new NotImplementedException();
}