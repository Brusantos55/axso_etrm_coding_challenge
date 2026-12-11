using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(30);

    public async Task<IEnumerable<PowerTrade>> GetTradesAsync(DateOnly tradeDate, CancellationToken ct)
    {
        var dateTime = tradeDate.ToDateTime(TimeOnly.MinValue);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var trades = await _inner.GetTradesAsync(dateTime)
                    .WaitAsync(AttemptTimeout, ct);
                return trades.ToList();
            }
            catch (Exception ex) when (ex is PowerServiceException or TimeoutException && attempt < _maxAttempts)
            {
                var wait = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt - 1), 30));
                _logger.LogWarning(ex,
                    "PowerService attempt {Attempt}/{MaxAttempts} failed for {TradeDate}. Retrying in {Wait}.",
                    attempt, _maxAttempts, tradeDate, wait);
                await _delay(wait).WaitAsync(ct);
            }
        }
    }
}