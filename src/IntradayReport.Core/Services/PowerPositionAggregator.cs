using Axpo;
using IntradayReport.Core.Domain;

namespace IntradayReport.Core.Services;

public sealed class PowerPositionAggregator
{
    private readonly TimeZoneInfo _timeZone;

    public PowerPositionAggregator(TimeZoneInfo timeZone) => _timeZone = timeZone;

    public IReadOnlyList<HourlyVolume> Aggregate(IEnumerable<PowerTrade> trades, DateOnly tradeDate)
        => throw new NotImplementedException();
}