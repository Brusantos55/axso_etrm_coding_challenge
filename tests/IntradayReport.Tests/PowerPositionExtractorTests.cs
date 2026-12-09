using Axpo;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace IntradayReport.Tests;

public class PowerPositionExtractorTests
{
    [Fact]
    public async Task RunAsync_QueriesTomorrow_NotToday()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var fixedNow = new DateTimeOffset(2026, 12, 8, 14, 37, 0, TimeSpan.FromHours(0));
        var timeProvider = new FixedTimeProvider(fixedNow, london);

        DateOnly? queriedDate = null;

        var mockTradeService = new Mock<ITradeService>();
        mockTradeService
            .Setup(s => s.GetTradesAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback<DateOnly, CancellationToken>((d, _) => queriedDate = d)
            .ReturnsAsync([PowerTrade.Create(fixedNow.DateTime.AddDays(1), 24)]);

        var aggregator = new PowerPositionAggregator(london);
        var csvWriter = new Mock<ICsvWriter>();
        csvWriter.Setup(w => w.Write(It.IsAny<IReadOnlyList<HourlyVolume>>()))
                 .Returns("/tmp/out.csv");

        var sut = new PowerPositionExtractor(
            mockTradeService.Object, aggregator, csvWriter.Object, timeProvider,
            NullLogger<PowerPositionExtractor>.Instance);

        await sut.RunAsync(CancellationToken.None);

        queriedDate.Should().Be(new DateOnly(2026, 12, 9));
    }

    [Fact]
    public async Task RunAsync_WhenTradeServiceFails_PropagatesException()
    {
        // El orquestador NO debe conocer IPowerService ni la implementación
        // concreta de TradeService. Mockeamos ITradeService directamente.
        var mockTradeService = new Mock<ITradeService>();
        mockTradeService
            .Setup(s => s.GetTradesAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var aggregator = new PowerPositionAggregator(TimeZoneInfo.Utc);
        var csvWriter = new Mock<ICsvWriter>();

        var sut = new PowerPositionExtractor(
            mockTradeService.Object, aggregator, csvWriter.Object,
            new FixedTimeProvider(DateTimeOffset.UtcNow, TimeZoneInfo.Utc),
            NullLogger<PowerPositionExtractor>.Instance);

        var act = () => sut.RunAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        csvWriter.Verify(w => w.Write(It.IsAny<IReadOnlyList<HourlyVolume>>()), Times.Never);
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