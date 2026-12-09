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

    public async Task<IEnumerable<PowerTrade>> GetTradesAsync(DateOnly tradeDate, CancellationToken ct)
    {
        var dateTime = tradeDate.ToDateTime(TimeOnly.MinValue);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _inner.GetTradesAsync(dateTime);
            }
            catch (PowerServiceException ex) when (attempt < _maxAttempts)
            {
                var wait = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));

                _logger.LogWarning(
                    ex,
                    "PowerService attempt {Attempt}/{MaxAttempts} failed. Retrying in {Wait}.",
                    attempt,
                    _maxAttempts,
                    wait);

                await _delay(wait);
            }
            catch (PowerServiceException ex)
            {
                _logger.LogError(
                    ex,
                    "PowerService failed after {MaxAttempts} attempts.",
                    _maxAttempts);

                throw;
            }
        }
    }
}