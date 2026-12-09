using Axpo;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using IntradayReport.Core.Services;
using Xunit;

namespace IntradayReport.Tests;

/// <summary>
/// Tests del wrapper que añade resiliencia a IPowerService.
///
/// Contexto: el DLL lanza PowerServiceException de forma intermitente.
/// Requisito 7: "It is not acceptable to miss a scheduled extract".
/// Por eso el wrapper reintenta con backoff exponencial y solo propaga el error
/// tras agotar los intentos.
///
/// Por qué la espera es inyectable (Func&lt;TimeSpan, Task&gt;):
///  - En producción, esperamos de verdad (Task.Delay).
///  - En tests, inyectamos un no-op para que los tests sean instantáneos.
///  - Sin esto, un test con 3 reintentos tardaría segundos reales.
/// </summary>
public class TradeServiceTests
{
    private static readonly DateOnly TradeDate = new(2015, 1, 4);

    /// <summary>
    /// Caso feliz: el servicio responde al primer intento. No debe reintentar.
    /// </summary>
    [Fact]
    public async Task GetTradesAsync_FirstAttemptSucceeds_ReturnsTrades()
    {
        var mock = new Mock<IPowerService>();
        var expected = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(expected);

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay, NullLogger<TradeService>.Instance);

        var result = await sut.GetTradesAsync(TradeDate, CancellationToken.None);

        result.Should().BeEquivalentTo(expected);
        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Once);
    }

    /// <summary>
    /// El servicio falla dos veces y acierta a la tercera. El wrapper debe reintentar
    /// y devolver el resultado sin propagar la excepción.
    /// </summary>
    [Fact]
    public async Task GetTradesAsync_RetriesOnFailure_EventuallySucceeds()
    {
        var mock = new Mock<IPowerService>();
        var expected = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };
        mock.SetupSequence(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ThrowsAsync(new PowerServiceException("transient 1"))
            .ThrowsAsync(new PowerServiceException("transient 2"))
            .ReturnsAsync(expected);

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay, NullLogger<TradeService>.Instance);

        var result = await sut.GetTradesAsync(TradeDate, CancellationToken.None);

        result.Should().BeEquivalentTo(expected);
        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Exactly(3));
    }

    /// <summary>
    /// El servicio falla siempre. Tras N intentos, el wrapper debe propagar
    /// la última PowerServiceException (no tragársela en silencio).
    /// </summary>
    [Fact]
    public async Task GetTradesAsync_AllAttemptsFail_Throws()
    {
        var mock = new Mock<IPowerService>();
        mock.Setup(s => s.GetTradesAsync(It.IsAny<DateTime>()))
            .ThrowsAsync(new PowerServiceException("permanent"));

        var sut = new TradeService(mock.Object, maxAttempts: 3, NoDelay, NullLogger<TradeService>.Instance);

        var act = () => sut.GetTradesAsync(TradeDate, CancellationToken.None);

        await act.Should().ThrowAsync<PowerServiceException>();
        mock.Verify(s => s.GetTradesAsync(It.IsAny<DateTime>()), Times.Exactly(3));
    }

    /// <summary>
    /// El wrapper debe usar el método ASÍNCRONO del DLL, no el síncrono.
    /// Bloquear un hilo en un Worker Service es un antipatrón.
    /// </summary>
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

    private static Task NoDelay(TimeSpan _) => Task.CompletedTask;
}