using Axpo;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace IntradayReport.Tests;

/// <summary>
/// El agregador trabaja internamente en UTC y convierte a Europe/London
/// sólo para formatear la hora de salida. Así los cambios de hora se
/// resuelven solos: en marzo falta una fila (23:00→22:00 saltando 01:00),
/// en octubre sobra una (dos 01:00 etiquetadas A y B).
/// </summary>
public class PowerPositionAggregatorTests
{
    private static readonly TimeZoneInfo LondonTz =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly PowerPositionAggregator _sut = new(LondonTz);

    [Fact]
    public void Aggregate_NormalDay_Returns24Buckets()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        Assert.Equal(24, result.Count);
    }

    [Fact]
    public void Aggregate_FirstBucket_IsPreviousDay23H00()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        Assert.Equal(new TimeOnly(23, 0), result[0].LocalTime);
        Assert.Null(result[0].Qualifier);
    }

    [Fact]
    public void Aggregate_LastBucket_Is22H00()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        Assert.Equal(new TimeOnly(22, 0), result[23].LocalTime);
    }

    [Fact]
    public void Aggregate_BucketsAreOrdered_23To22()
    {
        var trades = new[] { PowerTrade.Create(new DateTime(2015, 1, 4), 24) };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        var expected = new[]
        {
            new TimeOnly(23, 0), new TimeOnly(0, 0),  new TimeOnly(1, 0),  new TimeOnly(2, 0),
            new TimeOnly(3, 0),  new TimeOnly(4, 0),  new TimeOnly(5, 0),  new TimeOnly(6, 0),
            new TimeOnly(7, 0),  new TimeOnly(8, 0),  new TimeOnly(9, 0),  new TimeOnly(10, 0),
            new TimeOnly(11, 0), new TimeOnly(12, 0), new TimeOnly(13, 0), new TimeOnly(14, 0),
            new TimeOnly(15, 0), new TimeOnly(16, 0), new TimeOnly(17, 0), new TimeOnly(18, 0),
            new TimeOnly(19, 0), new TimeOnly(20, 0), new TimeOnly(21, 0), new TimeOnly(22, 0),
        };

        Assert.Equal(expected, result.Select(r => r.LocalTime).ToArray());
    }

    /// <summary>
    /// El primer bucket debe calcularse dinámicamente desde las 23:00 del día
    /// anterior en Europe/London (no depende del reloj del sistema).
    /// </summary>
    [Fact]
    public void Aggregate_ComputesFirstBucket_From23H00PreviousDay_InLondonTz()
    {
        var trade = PowerTrade.Create(new DateTime(2015, 6, 15), 24);

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2015, 6, 15));

        // 2015-06-15 en London es BST (UTC+1). 23:00 del 14/06 en London == 22:00 UTC.
        // El primer periodo debe ser exactamente esa hora de pared.
        Assert.Equal(new TimeOnly(23, 0), result[0].LocalTime);
        Assert.Equal(new TimeOnly(0, 0), result[1].LocalTime);
        Assert.Null(result[0].Qualifier);
    }

    [Fact]
    public void Aggregate_MultipleTrades_SumsVolumesPerHour()
    {
        var trades = new[]
        {
            BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(100d, 24)),
            BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(50d, 24)),
        };

        var result = _sut.Aggregate(trades, new DateOnly(2015, 1, 4));

        Assert.Equal(24, result.Count);
        Assert.All(result, r => Assert.Equal(150d, r.Volume));
    }

    [Fact]
    public void Aggregate_ReadmeExample_MatchesExpectedOutput()
    {
        var trade1 = BuildTrade(new DateTime(2015, 1, 4), Enumerable.Repeat(100d, 24));
        var trade2 = BuildTrade(new DateTime(2015, 1, 4),
            Enumerable.Range(1, 24).Select(p => p <= 11 ? 50d : -20d));

        var result = _sut.Aggregate(new[] { trade1, trade2 }, new DateOnly(2015, 1, 4));

        Assert.All(result.Take(11), r => Assert.Equal(150d, r.Volume));
        Assert.All(result.Skip(11), r => Assert.Equal(80d, r.Volume));
    }

    [Fact]
    public void Aggregate_MissingHours_ReportedAsZero()
    {
        var trade = BuildSparseTrade(new DateTime(2015, 1, 4), (1, 100d));

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2015, 1, 4));

        Assert.Equal(24, result.Count);
        Assert.Equal(100d, result[0].Volume);
        Assert.All(result.Skip(1), r => Assert.Equal(0d, r.Volume));
    }

    /// <summary>
    /// 2026-03-29: último domingo de marzo en UK. A las 01:00 UTC los relojes
    /// saltan de 01:00 GMT a 02:00 BST. La hora 01:00 no existe → 23 filas.
    /// </summary>
    [Fact]
    public void Aggregate_SpringForwardDay_Returns23Buckets_AndSkips01H00()
    {
        var trade = BuildTrade(new DateTime(2026, 3, 29), Enumerable.Repeat(1d, 23));

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2026, 3, 29));

        Assert.Equal(23, result.Count);
        Assert.DoesNotContain(new TimeOnly(1, 0), result.Select(r => r.LocalTime));
        Assert.Contains(new TimeOnly(2, 0), result.Select(r => r.LocalTime));
    }

    /// <summary>
    /// 2026-10-25: último domingo de octubre en UK. La hora 01:00 ocurre dos
    /// veces (BST y GMT). Se exponen como dos filas con Qualifier "A" y "B".
    /// </summary>
    [Fact]
    public void Aggregate_FallBackDay_Returns25Buckets_WithTwoLabelled01H00()
    {
        var volumes = new double[25];
        volumes[2] = 10d; // período 3 → primera 01:00 (BST)
        volumes[3] = 20d; // período 4 → segunda 01:00 (GMT)
        var trade = BuildTrade(new DateTime(2026, 10, 25), volumes);

        var result = _sut.Aggregate(new[] { trade }, new DateOnly(2026, 10, 25));

        Assert.Equal(25, result.Count);
        var oneAm = result.Where(r => r.LocalTime == new TimeOnly(1, 0)).ToList();
        Assert.Equal(2, oneAm.Count);
        Assert.Equal(10d, oneAm.Single(r => r.Qualifier == "A").Volume);
        Assert.Equal(20d, oneAm.Single(r => r.Qualifier == "B").Volume);
    }

    // ---------- Helpers ----------

    private static PowerTrade BuildTrade(DateTime date, IEnumerable<double> volumes)
    {
        var list = volumes.ToList();
        var trade = PowerTrade.Create(date, list.Count);
        for (var i = 0; i < list.Count; i++)
            SetVolume(trade.Periods, i, list[i]);
        return trade;
    }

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

        object boxed = periods[index]!;
        field.SetValue(boxed, volume);
        periods[index] = (PowerPeriod)boxed;
    }
}