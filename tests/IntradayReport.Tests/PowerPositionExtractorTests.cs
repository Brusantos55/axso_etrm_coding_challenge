using Axpo;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;

namespace IntradayReport.Tests;

public class PowerPositionExtractorTests
{
    [Fact]
    public async Task RunAsync_Before23_QueriesNextDay()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var fixedNow = new DateTimeOffset(2026, 10, 10, 14, 0, 0, TimeSpan.FromHours(1));
        var timeProvider = new FixedTimeProvider(fixedNow, london);

        DateOnly? queriedDate = null;
        var mockTradeService = new Mock<ITradeService>();
        mockTradeService
            .Setup(s => s.GetTradesAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback<DateOnly, CancellationToken>((d, _) => queriedDate = d)
            .ReturnsAsync(new[] { PowerTrade.Create(new DateTime(2026, 10, 11), 24) });

        var sut = CreateSut(mockTradeService);

        await sut.RunAsync(fixedNow, CancellationToken.None);

        Assert.Equal(new DateOnly(2026, 10, 11), queriedDate);
    }

    [Fact]
    public async Task RunAsync_After23_AdvancesElectricDay_AndQueriesNextDayPlusOne()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var fixedNow = new DateTimeOffset(2026, 10, 10, 23, 15, 0, TimeSpan.FromHours(1));
        var timeProvider = new FixedTimeProvider(fixedNow, london);

        DateOnly? queriedDate = null;
        var mockTradeService = new Mock<ITradeService>();
        mockTradeService
            .Setup(s => s.GetTradesAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback<DateOnly, CancellationToken>((d, _) => queriedDate = d)
            .ReturnsAsync(new[] { PowerTrade.Create(new DateTime(2026, 10, 12), 24) });

        var sut = CreateSut(mockTradeService);

        await sut.RunAsync(fixedNow, CancellationToken.None);

        Assert.Equal(new DateOnly(2026, 10, 12), queriedDate);
    }

    [Fact]
    public async Task RunAsync_WhenTradeServiceFails_PropagatesException()
    {
        var mockTradeService = new Mock<ITradeService>();
        mockTradeService
            .Setup(s => s.GetTradesAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var csvWriter = new Mock<ICsvWriter>();

        var sut = new PowerPositionExtractor(
            mockTradeService.Object,
            new PowerPositionAggregator(
                TimeZoneInfo.FindSystemTimeZoneById("Europe/London"), 
                NullLogger<PowerPositionAggregator>.Instance),
            csvWriter.Object,
            NullLogger<PowerPositionExtractor>.Instance);

        var fixedNow = new DateTimeOffset(2026, 10, 10, 14, 0, 0, TimeSpan.FromHours(1));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.RunAsync(fixedNow, CancellationToken.None));

        csvWriter.Verify(w => w.Write(It.IsAny<IReadOnlyList<HourlyVolume>>(), fixedNow), Times.Never);
    }

    private static PowerPositionExtractor CreateSut(
        Mock<ITradeService> mockTradeService)
    {
        var fixedNow = new DateTimeOffset(2026, 10, 10, 14, 0, 0, TimeSpan.FromHours(1));
        var csvWriter = new Mock<ICsvWriter>();
        csvWriter.Setup(w => w.Write(It.IsAny<IReadOnlyList<HourlyVolume>>(), fixedNow))
                 .Returns("/tmp/out.csv");

        return new PowerPositionExtractor(
            mockTradeService.Object,
            new PowerPositionAggregator(
                TimeZoneInfo.FindSystemTimeZoneById("Europe/London"), 
                NullLogger<PowerPositionAggregator>.Instance),
            csvWriter.Object,
            NullLogger<PowerPositionExtractor>.Instance);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        private readonly TimeZoneInfo _tz;
        public FixedTimeProvider(DateTimeOffset now, TimeZoneInfo tz) { _now = now; _tz = tz; }
        public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => _tz;
    }
}