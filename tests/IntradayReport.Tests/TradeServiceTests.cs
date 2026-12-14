using Axpo;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using IntradayReport.Core.Services;

namespace IntradayReport.Tests;

public class TradeServiceTests
{
    private static readonly DateOnly TradeDate = new(2015, 1, 4);

    [Fact]
    public async Task GetTradesAsync_FirstAttemptSucceeds_ReturnsTrades()
    {
        var mock = new Mock<IPowerService>();
        var expected = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(expected);

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay,
            NullLogger<TradeService>.Instance);

        var result = await sut.GetTradesAsync(TradeDate, CancellationToken.None);

        Assert.Equal(expected, result);
        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Once);
    }

    [Fact]
    public async Task GetTradesAsync_RetriesOnFailure_EventuallySucceeds()
    {
        var mock = new Mock<IPowerService>();
        var expected = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };
        mock.SetupSequence(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ThrowsAsync(new PowerServiceException("transient 1"))
            .ThrowsAsync(new PowerServiceException("transient 2"))
            .ReturnsAsync(expected);

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay,
            NullLogger<TradeService>.Instance);

        var result = await sut.GetTradesAsync(TradeDate, CancellationToken.None);

        Assert.Equal(expected, result);
        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Exactly(3));
    }

    [Fact]
    public async Task GetTradesAsync_AllAttemptsFail_Throws()
    {
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ThrowsAsync(new PowerServiceException("permanent"));

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay,
            NullLogger<TradeService>.Instance);

        await Assert.ThrowsAsync<PowerServiceException>(
            () => sut.GetTradesAsync(TradeDate, CancellationToken.None));

        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Exactly(3));
    }

    [Fact]
    public async Task GetTradesAsync_UsesAsyncApi_NotSync()
    {
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(Array.Empty<PowerTrade>());
        var sut = new TradeService(mock.Object, 3, NoDelay, NullLogger<TradeService>.Instance);

        await sut.GetTradesAsync(TradeDate, CancellationToken.None);

        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Once);
        mock.Verify(s => s.GetTrades(It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task GetTradesAsync_HangingService_TimesOut()
    {
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .Returns(async () => { await Task.Delay(Timeout.Infinite); return Array.Empty<PowerTrade>(); });

        var sut = new TradeService(mock.Object, maxAttempts: 1, NoDelay, NullLogger<TradeService>.Instance);

        await Assert.ThrowsAsync<TimeoutException>(
            () => sut.GetTradesAsync(TradeDate, CancellationToken.None));
    }

    private static Task NoDelay(TimeSpan _, CancellationToken __) => Task.CompletedTask;
}

public class PowerServiceDstTests
{
    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(2026, 10, 25, 25)]
    [InlineData(2027, 3, 28, 23)]
    public async Task RealDll_ReturnsExpectedPeriods(int year, int month, int day, int expected)
    {
        var service = new PowerService();

        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                var trades = await service.GetTradesAsync(new DateTime(year, month, day));
                Assert.All(trades, t => Assert.Equal(expected, t.Periods.Length));
                return;
            }
            catch (PowerServiceException) { }
        }

        Assert.Fail("PowerService falló 20 veces seguidas.");
    }
}