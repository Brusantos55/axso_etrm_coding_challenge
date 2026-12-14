using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;

namespace IntradayReport.Tests;

public class CsvWriterTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DateTimeOffset extractTime;


    public CsvWriterTests()
    {
        extractTime = new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero);
        _tempDir = Path.Combine(Path.GetTempPath(), "pp-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Write_ProducesExpectedHeader()
    {
        var sut = CreateSut();
        var path = sut.Write(BuildSampleVolumes(), extractTime);
        var lines = File.ReadAllLines(path);

        Assert.Equal("Local Time,Volume", lines[0]);
    }

    [Fact]
    public void Write_Produces24DataRows_WithHHmmFormat()
    {
        var sut = CreateSut();
        var path = sut.Write(BuildSampleVolumes(), extractTime);
        var lines = File.ReadAllLines(path);

        Assert.Equal(25, lines.Length);
        Assert.StartsWith("23:00,", lines[1]);
        Assert.StartsWith("00:00,", lines[2]);
        Assert.StartsWith("22:00,", lines[24]);
    }

    [Fact]
    public void Write_FilenameMatchesPattern_UsingLocalTime()
    {
        var sut = CreateSut();
        var path = sut.Write(BuildSampleVolumes(), extractTime);

        Assert.Equal("PowerPosition_20150104_1837.csv", Path.GetFileName(path));
    }

    [Fact]
    public void Write_OnFilenameCollision_AppendsIncrementalSuffix()
    {
        var sut = CreateSut();
        var volumes = BuildSampleVolumes();

        var first = sut.Write(volumes, extractTime);
        var second = sut.Write(volumes, extractTime);
        var third = sut.Write(volumes, extractTime);

        Assert.Equal("PowerPosition_20150104_1837.csv", Path.GetFileName(first));
        Assert.Equal("PowerPosition_20150104_1837_1.csv", Path.GetFileName(second));
        Assert.Equal("PowerPosition_20150104_1837_2.csv", Path.GetFileName(third));
    }

    [Fact]
    public void Write_UsesConfiguredFolder()
    {
        var sut = CreateSut();
        var path = sut.Write(BuildSampleVolumes(), extractTime);

        Assert.Equal(_tempDir, Path.GetDirectoryName(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Write_LeavesNoTempFilesBehind()
    {
        var sut = CreateSut();
        sut.Write(BuildSampleVolumes(), extractTime);

        var files = Directory.GetFiles(_tempDir);
        Assert.Single(files);
        Assert.Equal(".csv", Path.GetExtension(files[0]));
    }

    [Fact]
    public void Write_FallBackDay_Emits25Rows_WithRepeated01H00()
    {
        var sut = CreateSut();

        // Día de 25 horas: 23:00, 00:00, 01:00 (×2), 02:00..22:00.
        // Sin sufijos A/B en el CSV: la hora 01:00 aparece dos veces, en orden.
        var volumes = new List<HourlyVolume>
        {
            new(new TimeOnly(23, 0), 1m),
            new(new TimeOnly(0, 0),  1m),
            new(new TimeOnly(1, 0),  10m),
            new(new TimeOnly(1, 0),  20m),
        };
        for (var h = 2; h <= 22; h++)
            volumes.Add(new HourlyVolume(new TimeOnly(h, 0), 1m));

        var path = sut.Write(volumes, extractTime);
        var lines = File.ReadAllLines(path);

        Assert.Equal(26, lines.Length); // cabecera + 25
        Assert.Contains("01:00,10", lines);
        Assert.Contains("01:00,20", lines);

        // Las dos filas de 01:00 son consecutivas.
        var idx1 = Array.IndexOf(lines, "01:00,10");
        var idx2 = Array.IndexOf(lines, "01:00,20");
        Assert.Equal(idx1 + 1, idx2);
    }

    [Fact]
    public void Write_SpringForwardDay_Emits23Rows_Skipping01H00()
    {
        var sut = CreateSut();

        // Día de 23 horas: 23:00, 00:00, 02:00..22:00
        var volumes = new List<HourlyVolume> { new(new TimeOnly(23, 0), 1m), new(new TimeOnly(0, 0), 1m) };
        for (var h = 2; h <= 22; h++)
            volumes.Add(new HourlyVolume(new TimeOnly(h, 0), 1m));

        var lines = File.ReadAllLines(sut.Write(volumes, extractTime));

        Assert.Equal(24, lines.Length); // cabecera + 23
        Assert.DoesNotContain(lines, l => l.StartsWith("01:00"));
        Assert.Contains(lines, l => l.StartsWith("02:00"));
    }

    [Fact]
    public void Write_FormatsVolume_UpToSixDecimals_NoTrailingZeros()
    {
        // Volumen es decimal en dominio; el CSV usa "0.######":
        // hasta 6 decimales, sin ceros de relleno al final.
        var sut = CreateSut();
        var volumes = new[]
        {
            new HourlyVolume(new TimeOnly(23, 0), 100.5m),
            new HourlyVolume(new TimeOnly(0, 0),  -20m),
            new HourlyVolume(new TimeOnly(1, 0),  1234.567m),
            new HourlyVolume(new TimeOnly(2, 0),  0.000001m),
            new HourlyVolume(new TimeOnly(3, 0),  100.123456m),
            new HourlyVolume(new TimeOnly(4, 0),  100m),
        };

        var lines = File.ReadAllLines(sut.Write(volumes, extractTime));

        Assert.Equal("23:00,100.5",       lines[1]);
        Assert.Equal("00:00,-20",         lines[2]);
        Assert.Equal("01:00,1234.567",    lines[3]);
        Assert.Equal("02:00,0.000001",    lines[4]);
        Assert.Equal("03:00,100.123456",  lines[5]);
        Assert.Equal("04:00,100",         lines[6]);
    }

    [Theory]
    [InlineData("100",        "100")]
    [InlineData("100.5",      "100.5")]
    [InlineData("100.123456", "100.123456")]
    [InlineData("0.000001",   "0.000001")]
    [InlineData("-0.000001",  "-0.000001")]
    public void Write_FormatsVolume_ParsingDecimalFromString(string input, string expectedCell)
    {
        // El valor se pasa como string porque [InlineData] no admite literales
        // decimal; el decimal.Parse evita cualquier ambigüedad double→decimal.
        var volume = decimal.Parse(input, CultureInfo.InvariantCulture);
        var sut = CreateSut();
        var volumes = new[] { new HourlyVolume(new TimeOnly(0, 0), volume) };

        var lines = File.ReadAllLines(sut.Write(volumes, extractTime));

        Assert.Equal($"00:00,{expectedCell}", lines[1]);
    }

    private CsvWriter CreateSut() =>
        new(_tempDir, NullLogger<CsvWriter>.Instance);

    private static IReadOnlyList<HourlyVolume> BuildSampleVolumes() =>
        Enumerable.Range(0, 24)
            .Select(i => new HourlyVolume(
                TimeOnly.FromTimeSpan(TimeSpan.FromHours((23 + i) % 24)),
                i + 1m))
            .ToArray();

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone =>
            TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    }
}