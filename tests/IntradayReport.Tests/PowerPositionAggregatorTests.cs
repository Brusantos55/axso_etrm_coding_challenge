using Axpo;
using FluentAssertions;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace IntradayReport.Tests;

/// <summary>
/// Tests del componente que convierte una lista de PowerTrade (cada uno con sus PowerPeriod)
/// en 24 filas de volumen agregado por hora local, empezando a las 23:00 del día anterior.
///
/// Por qué este componente se testea de forma pura (sin IPowerService, sin I/O):
///  - Es la parte donde se concentran TODAS las reglas de negocio del README.
///  - Es puro: recibe datos, devuelve datos. Cero dependencias externas → tests rápidos.
///  - Los errores de DST y de orden de horas son los que más cuesta detectar en producción,
///    así que aquí es donde invertimos más tests.
/// </summary>
public class PowerPositionAggregatorTests
{
    // Zona horaria real de Londres, la misma que usará producción.
    private static readonly TimeZoneInfo LondonTz =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly PowerPositionAggregator _sut = new(LondonTz);

    /// <summary>
    /// Un día normal (sin cambio de hora) debe producir exactamente 24 filas.
    /// Si devuelve 23 o 25, el mapeo de períodos está mal.
    /// </summary>
    [Fact]
    public void Aggregate_NormalDay_Returns24Buckets()
    {
        var trades = new[]
        {
            PowerTrade.Create(new DateTime(2015, 1, 4), 24)
        };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        result.Should().HaveCount(24);
    }

    /// <summary>
    /// El primer bucket debe ser 23:00 (inicio del día operativo, día anterior).
    /// Es la comprobación directa del requisito: "actual local start time of the day is 23:00".
    /// </summary>
    [Fact]
    public void Aggregate_FirstBucket_IsPreviousDay23H00()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        result[0].LocalTime.Should().Be(new TimeOnly(23, 0));
    }

    /// <summary>
    /// El último bucket debe ser 22:00 (última hora del día operativo, mismo día consultado).
    /// </summary>
    [Fact]
    public void Aggregate_LastBucket_Is22H00()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        result[23].LocalTime.Should().Be(new TimeOnly(22, 0));
    }

    /// <summary>
    /// El orden de los buckets debe ser 23:00, 00:00, 01:00, ..., 22:00.
    /// No basta con tener 24 filas: tienen que estar en el orden del día operativo.
    /// </summary>
    [Fact]
    public void Aggregate_BucketsAreOrdered_23To22()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        var expected = new[]
        {
            new TimeOnly(23,0), new TimeOnly(0,0), new TimeOnly(1,0), new TimeOnly(2,0),
            new TimeOnly(3,0),  new TimeOnly(4,0), new TimeOnly(5,0), new TimeOnly(6,0),
            new TimeOnly(7,0),  new TimeOnly(8,0), new TimeOnly(9,0), new TimeOnly(10,0),
            new TimeOnly(11,0), new TimeOnly(12,0), new TimeOnly(13,0), new TimeOnly(14,0),
            new TimeOnly(15,0), new TimeOnly(16,0), new TimeOnly(17,0), new TimeOnly(18,0),
            new TimeOnly(19,0), new TimeOnly(20,0), new TimeOnly(21,0), new TimeOnly(22,0),
        };
        result.Select(r => r.LocalTime).Should().Equal(expected);
    }

    /// <summary>
    /// Comprobación de suma con múltiples trades. Es el caso de uso real:
    /// varios trades contribuyen a la misma hora, el volumen se suma.
    /// Usamos PowerTrade.Create para generar trades uniformes.
    /// </summary>
    [Fact]
    public void Aggregate_MultipleTrades_SumsVolumesPerHour()
    {
        // Creamos dos trades de 24 períodos. El primero con 100 en cada período,
        // el segundo con 50 en cada período. Esperamos 150 por hora.
        var trades = new[]
        {
            BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(100d, 24)),
            BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(50d, 24)),
        };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        result.Should().HaveCount(24);
        result.Should().OnlyContain(r => r.Volume == 150d);
    }

    /// <summary>
    /// Reproduce el ejemplo completo del README: Trade 1 (todo 100) + Trade 2 (50 en períodos 1-11,
    /// -20 en períodos 12-24) debe dar 150 en las 11 primeras horas y 80 en las 13 restantes.
    /// Este test es la "prueba de aceptación" del challenge: si pasa, cumples el enunciado.
    /// </summary>
    [Fact]
    public void Aggregate_ReadmeExample_MatchesExpectedOutput()
    {
        var trade1 = BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(100d, 24));
        var trade2Volumes = Enumerable.Range(1, 24)
            .Select(p => p <= 11 ? 50d : -20d);
        var trade2 = BuildTrade(new DateTime(2015, 1, 4), trade2Volumes);

        var result = _sut.Aggregate(new[] { trade1, trade2 }, new DateOnly(2015, 1, 4));

        // 23:00 a 09:00 → 150 (11 horas)
        result.Take(11).Should().OnlyContain(r => r.Volume == 150d);
        // 10:00 a 22:00 → 80 (13 horas)
        result.Skip(11).Should().OnlyContain(r => r.Volume == 80d);
    }

    /// <summary>
    /// Las horas sin trades deben aparecer con volumen 0, no omitirse.
    /// El README exige 24 filas siempre; una hora sin actividad es una hora con volumen 0.
    /// </summary>
    [Fact]
    public void Aggregate_MissingHours_ReportedAsZero()
    {
        // Un trade con solo el período 1 con volumen 100. El resto, sin datos.
        var trade = BuildSparseTrade(new DateTime(2015, 1, 4), (1, 100d));

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2015, 1, 4));

        result.Should().HaveCount(24);
        result[0].Volume.Should().Be(100d);  // 23:00 tiene el período 1
        result.Skip(1).Should().OnlyContain(r => r.Volume == 0d);
    }

    /// <summary>
    /// Día de cambio de hora de primavera (último domingo de marzo).
    /// Los relojes saltan de 01:00 a 02:00, así que la hora 02:00 NO existe.
    /// Debe devolver 23 filas: 23, 0, 1, 3, 4, ..., 22.
    /// Si tu código asume siempre 24, este test fallará y te avisará del bug
    /// antes de que el trader reciba un CSV mal formado.
    /// </summary>
    [Fact]
    public void Aggregate_SpringForwardDay_Returns23Buckets_AndSkips02H00()
    {
        // 2026-03-29 es el último domingo de marzo de 2026 en UK. Confirmado.
        var trade = BuildTrade(new DateTime(2026, 3, 29), Enumerable.Repeat(1d, 23));

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2026, 3, 29));

        result.Should().HaveCount(23);
        result.Select(r => r.LocalTime).Should().NotContain(new TimeOnly(2, 0));
    }

    /// <summary>
    /// Día de cambio de hora de otoño (último domingo de octubre, 2026-10-25 en UK).
    /// La hora 01:00 ocurre DOS veces (BST y GMT). Se exponen como dos filas
    /// separadas con Qualifier distinto, priorizando visibilidad sobre formato.
    /// Debe devolver 25 filas, con dos entradas LocalTime=01:00 y Qualifier "BST"/"GMT".
    /// </summary>
    [Fact]
    public void Aggregate_FallBackDay_Returns25Buckets_WithTwoLabelled01H00()
    {
        var volumes = new double[25];
        volumes[2] = 10d; // período 3 → 01:00 BST
        volumes[3] = 20d; // período 4 → 01:00 GMT
        var trade = BuildTrade(new DateTime(2026, 10, 25), volumes);

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2026, 10, 25));

        result.Should().HaveCount(25);
        var oneAm = result.Where(r => r.LocalTime == new TimeOnly(1, 0)).ToList();
        oneAm.Should().HaveCount(2);
        oneAm.Single(r => r.Qualifier == "BST").Volume.Should().Be(10d);
        oneAm.Single(r => r.Qualifier == "GMT").Volume.Should().Be(20d);
    }

    // ---------- Helpers ----------

    /// <summary>
    /// Construye un PowerTrade con la fecha y la lista de volúmenes dada.
    /// Usa PowerTrade.Create (que devuelve períodos en blanco) y luego rellena los volúmenes.
    /// </summary>
    private static PowerTrade BuildTrade(DateTime date, IEnumerable<double> volumes)
    {
        var list = volumes.ToList();
        var trade = PowerTrade.Create(date, list.Count);
        for (var i = 0; i < list.Count; i++)
            SetVolume(trade.Periods, i, list[i]);
        return trade;
    }

    /// <summary>
    /// Construye un PowerTrade con volúmenes dispersos: solo los períodos indicados tienen valor.
    /// Los demás quedan a 0.
    /// </summary>
    private static PowerTrade BuildSparseTrade(DateTime date, params (int Period, double Volume)[] entries)
    {
        var trade = PowerTrade.Create(date, 24);
        foreach (var (p, v) in entries)
            SetVolume(trade.Periods, p - 1, v);
        return trade;
    }

    private static void SetVolume(PowerPeriod[] periods, int index, double volume)
    {
        var field = typeof(PowerPeriod).GetField(
            "<Volume>k__BackingField",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("No se encontró el backing field de Volume.");

        // Si PowerPeriod es struct, hay que boxear, mutar y reasignar.
        // Si es class, la reasignación es redundante pero inofensiva.
        object boxed = periods[index]!;
        field.SetValue(boxed, volume);
        periods[index] = (PowerPeriod)boxed;
    }
}