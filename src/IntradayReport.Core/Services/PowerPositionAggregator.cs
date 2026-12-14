using Axpo;
using IntradayReport.Core.Domain;
using Microsoft.Extensions.Logging;

namespace IntradayReport.Core.Services;

public sealed class PowerPositionAggregator
{
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<PowerPositionAggregator> _logger;

    public PowerPositionAggregator(TimeZoneInfo timeZone, ILogger<PowerPositionAggregator> logger)
    {
        _timeZone = timeZone;
        _logger   = logger;
    }

    public IReadOnlyList<HourlyVolume> Aggregate(IEnumerable<PowerTrade> trades, DateOnly tradeDate)
    {
        var tradeList = trades?.ToList() ?? new List<PowerTrade>();
        if (tradeList.Count == 0)
        {
            throw new InvalidOperationException(
                $"No trades returned for {tradeDate:yyyy-MM-dd}; refusing to publish empty CSV.");
        }
        if (tradeList.All(t => t.Periods.Length == 0))
        {
            throw new InvalidOperationException(
                $"Trades for {tradeDate:yyyy-MM-dd} contain no periods; refusing to publish empty CSV.");
        }

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.AddDays(-1).ToDateTime(new TimeOnly(23, 0)), _timeZone);

        var endUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.ToDateTime(new TimeOnly(23, 0)), _timeZone);

        var bucketCount = (int)(endUtc - startUtc).TotalHours;

        var volumes = new decimal[bucketCount];
        foreach (var trade in tradeList)
        {
            foreach (var period in trade.Periods)
            {
                var index = period.Period - 1;
                if (index < 0 || index >= bucketCount)
                {
                    throw new InvalidOperationException(
                        $"Period {period.Period} out of range [1, {bucketCount}] for trade on {tradeDate:yyyy-MM-dd} " +
                        $"({_timeZone.Id}); refusing to publish partial CSV.");
                }

                try
                {
                    var volume = Math.Round(
                        Convert.ToDecimal(period.Volume),
                        6, MidpointRounding.AwayFromZero);
                    volumes[index] += volume;
                }
                catch (OverflowException ex)
                {
                    _logger.LogError(ex,
                        "Volume overflow aggregating period {Period} (raw={RawVolume}) " +
                        "for trade on {TradeDate} ({TimeZone}); aborting aggregate.",
                        period.Period, period.Volume, tradeDate, _timeZone.Id);
                    throw;
                }
            }
        }

        var localTimes = new TimeOnly[bucketCount];
        for (var i = 0; i < bucketCount; i++)
        {
            var instantUtc = startUtc.AddHours(i);
            var local = TimeZoneInfo.ConvertTimeFromUtc(instantUtc, _timeZone);
            localTimes[i] = TimeOnly.FromDateTime(local);
        }

        var occurrences = new Dictionary<TimeOnly, int>();
        foreach (var lt in localTimes)
            occurrences[lt] = occurrences.GetValueOrDefault(lt) + 1;

        var seen = new Dictionary<TimeOnly, int>();
        var result = new List<HourlyVolume>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            string? qualifier = null;
            if (occurrences[localTimes[i]] > 1)
            {
                var idx = seen.GetValueOrDefault(localTimes[i]);
                qualifier = ((char)('A' + idx)).ToString(); 
                seen[localTimes[i]] = idx + 1;
            }
            result.Add(new HourlyVolume(localTimes[i], volumes[i], qualifier));
        }

        return result;
    }

}