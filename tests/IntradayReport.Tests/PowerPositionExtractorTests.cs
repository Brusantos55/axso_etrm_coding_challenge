using Axpo;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace IntradayReport.Tests;

/// <summary>
/// Tests del orquestador: une TradeService + Aggregator + CsvWriter.
///
/// Aquí NO testeamos la lógica de negocio (ya cubierta arriba), sino la
/// CORRECTA CABLEACIÓN: que el orquestador pide la fecha correcta,
/// pasa los trades al agregador, escribe el CSV y no se traga errores.
///
/// Test estrella: verifica que la fecha consultada al DLL es "mañana"
/// (day-ahead), no "hoy". Si esto está mal, el trader recibe el informe
/// de un día equivocado y opera con una posición que no es la suya.
/// </summary>
public class PowerPositionExtractorTests
{
    [Fact]
    public async Task RunAsync_QueriesTomorrow_NotToday()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var fixedNow = new DateTimeOffset(2026, 12, 8, 14, 37, 0, TimeSpan.FromHours(0));
        var timeProvider = new FixedTimeProvider(fixedNow, london);

        DateTime? queriedDate = null;
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .Callback<DateTime>(d => queriedDate = d)
            .ReturnsAsync(new[] { PowerTrade.Create(fixedNow.DateTime.AddDays(1), 24) });

        var tradeService = new TradeService(mock.Object, 3, _ => Task.CompletedTask, NullLogger<TradeService>.Instance);
        var aggregator = new PowerPositionAggregator(london);
        var csvWriter = new Mock<ICsvWriter>();
        csvWriter.Setup(w => w.Write(It.IsAny<IReadOnlyList<HourlyVolume>>()))
                 .Returns("/tmp/out.csv");

        var sut = new PowerPositionExtractor(
            tradeService, aggregator, csvWriter.Object, timeProvider, NullLogger<PowerPositionExtractor>.Instance);

        await sut.RunAsync(CancellationToken.None);

        queriedDate.Should().Be(new DateTime(2026, 12, 9));
    }

    [Fact]
    public async Task RunAsync_WhenTradeServiceFails_PropagatesException()
    {
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ThrowsAsync(new PowerServiceException("boom"));

        var tradeService = new TradeService(mock.Object, 3, _ => Task.CompletedTask, NullLogger<TradeService>.Instance);
        var aggregator = new PowerPositionAggregator(TimeZoneInfo.Utc);
        var csvWriter = new Mock<ICsvWriter>();

        var sut = new PowerPositionExtractor(
            tradeService, aggregator, csvWriter.Object,
            new FixedTimeProvider(DateTimeOffset.UtcNow, TimeZoneInfo.Utc),
            NullLogger<PowerPositionExtractor>.Instance);

        var act = () => sut.RunAsync(CancellationToken.None);

        await act.Should().ThrowAsync<PowerServiceException>();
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