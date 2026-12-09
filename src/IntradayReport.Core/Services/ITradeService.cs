using Axpo;

namespace IntradayReport.Core.Services;

public interface ITradeService
{
    Task<IEnumerable<PowerTrade>> GetTradesAsync(DateOnly tradeDate, CancellationToken ct);
}