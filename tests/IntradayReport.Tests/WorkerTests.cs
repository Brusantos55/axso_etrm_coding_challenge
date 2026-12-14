using Axpo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using IntradayReport.Core.Configuration;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using WorkerType = IntradayReport.Worker.Worker;
using Xunit;

namespace IntradayReport.Tests;

public class WorkerTests
{
    private static readonly DateTimeOffset BaseTime =
        new(2024, 1, 15, 12, 0, 0, TimeSpan.Zero);

    private static WorkerType CreateWorker(
        FakeTimeProvider timeProvider,
        ITradeService tradeService,
        out FakeLogger<WorkerType> logger)
    {
        var aggregator = new PowerPositionAggregator(
            TimeZoneInfo.Utc, NullLogger<PowerPositionAggregator>.Instance);

        var extractor = new PowerPositionExtractor(
            tradeService, aggregator, new NoopCsvWriter(),
            NullLogger<PowerPositionExtractor>.Instance);

        logger  = new FakeLogger<WorkerType>();
        var options = new ExtractOptions(IntervalMinutes: 1, OutputFolder: "/tmp");
        return new WorkerType(extractor, options, timeProvider, logger);
    }

    [Fact]
    public async Task Worker_RespectsMaxConcurrent_AndLogsLostTicks()
    {
        var tp      = new FakeTimeProvider(BaseTime);
        var blocker = new BlockingTradeService();
        var worker  = CreateWorker(tp, blocker, out var logger);

        await worker.StartAsync(default);

        await WaitUntilAsync(() => blocker.Calls >= 1);

        tp.Advance(TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() => blocker.Calls >= 2);
        tp.Advance(TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() => blocker.Calls >= 3);

        tp.Advance(TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() =>
            logger.Collector.GetSnapshot().Any(r => r.Message.Contains("LOST")));

        Assert.Equal(3, blocker.Calls);

        var lost = Assert.Single(
            logger.Collector.GetSnapshot(), r => r.Message.Contains("LOST"));
        Assert.Equal(LogLevel.Warning, lost.Level);
        Assert.Contains("(3/3)", lost.Message);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task Worker_LogsAbandoned_WhenCancelledMidExtraction()
    {
        var tp      = new FakeTimeProvider(BaseTime);
        var blocker = new BlockingTradeService();
        var worker  = CreateWorker(tp, blocker, out var logger);

        await worker.StartAsync(default);
        await WaitUntilAsync(() => blocker.Calls >= 1);

        await worker.StopAsync(default);

        var abandoned = Assert.Single(
            logger.Collector.GetSnapshot(), r => r.Message.Contains("abandoned"));
        Assert.Equal(LogLevel.Warning, abandoned.Level);
        Assert.Contains("no CSV written", abandoned.Message);
    }

    private static async Task WaitUntilAsync(Func<bool> cond, int timeoutMs = 2_000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(5);
    }

    private sealed class BlockingTradeService : ITradeService
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public async Task<IEnumerable<PowerTrade>> GetTradesAsync(
            DateOnly tradeDate, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(Timeout.Infinite, ct);
            return Array.Empty<PowerTrade>();
        }
    }

    private sealed class NoopCsvWriter : ICsvWriter
    {
        public string Write(IReadOnlyList<HourlyVolume> volumes, DateTimeOffset extractTime)
            => Path.Combine(Path.GetTempPath(), "noop.csv");
    }
}