using Microsoft.Extensions.Logging.Abstractions;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace PowerPosition.Tests;

public class CsvWriterTests : IDisposable
{
    private readonly string _tempDir;

    public CsvWriterTests()
    {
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
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var path = sut.Write(BuildSampleVolumes());
        var lines = File.ReadAllLines(path);

        Assert.Equal("Local Time,Volume", lines[0]);
    }

    [Fact]
    public void Write_Produces24DataRows_WithHHmmFormat()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var path = sut.Write(BuildSampleVolumes());
        var lines = File.ReadAllLines(path);

        Assert.Equal(25, lines.Length);
        Assert.StartsWith("23:00,", lines[1]);
        Assert.StartsWith("00:00,", lines[2]);
        Assert.StartsWith("22:00,", lines[24]);
    }

    [Fact]
    public void Write_FilenameMatchesPattern_UsingLocalTime()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var extractUtc = new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero);
        var extractLondon = TimeZoneInfo.ConvertTime(extractUtc, london);
        var sut = CreateSut(extractLondon);

        var path = sut.Write(BuildSampleVolumes());

        Assert.Equal("PowerPosition_20150104_1837.csv", Path.GetFileName(path));
    }

    [Fact]
    public void Write_OnFilenameCollision_AppendsIncrementalSuffix()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = BuildSampleVolumes();

        var first = sut.Write(volumes);
        var second = sut.Write(volumes);
        var third = sut.Write(volumes);

        Assert.Equal("PowerPosition_20150104_1837.csv", Path.GetFileName(first));
        Assert.Equal("PowerPosition_20150104_1837_1.csv", Path.GetFileName(second));
        Assert.Equal("PowerPosition_20150104_1837_2.csv", Path.GetFileName(third));
    }

    [Fact]
    public void Write_UsesConfiguredFolder()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var path = sut.Write(BuildSampleVolumes());

        Assert.Equal(_tempDir, Path.GetDirectoryName(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Write_LeavesNoTempFilesBehind()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        sut.Write(BuildSampleVolumes());

        var files = Directory.GetFiles(_tempDir);
        Assert.Single(files);
        Assert.Equal(".csv", Path.GetExtension(files[0]));
    }

    [Fact]
    public void Write_FallBackDay_EmitsTwoLabelledRows()
    {
        var sut = CreateSut(new DateTimeOffset(2026, 10, 25, 14, 37, 0, TimeSpan.Zero));

        // Día de 25 horas: 23:00, 00:00, 01:00 A, 01:00 B, 02:00..22:00
        var volumes = new List<HourlyVolume>
        {
            new(new TimeOnly(23, 0), 1d),
            new(new TimeOnly(0, 0),  1d),
            new(new TimeOnly(1, 0),  10d, "A"),
            new(new TimeOnly(1, 0),  20d, "B"),
        };
        for (var h = 2; h <= 22; h++)
            volumes.Add(new HourlyVolume(new TimeOnly(h, 0), 1d));

        var path = sut.Write(volumes);
        var lines = File.ReadAllLines(path);

        Assert.Equal(26, lines.Length); // cabecera + 25
        Assert.Contains("01:00 A,10.00", lines);
        Assert.Contains("01:00 B,20.00", lines);
    }

    [Fact]
    public void Write_SpringForwardDay_Emits23Rows_Skipping01H00()
    {
        var sut = CreateSut(new DateTimeOffset(2026, 3, 29, 14, 37, 0, TimeSpan.Zero));

        // Día de 23 horas: 23:00, 00:00, 02:00..22:00
        var volumes = new List<HourlyVolume> { new(new TimeOnly(23, 0), 1d), new(new TimeOnly(0, 0), 1d) };
        for (var h = 2; h <= 22; h++)
            volumes.Add(new HourlyVolume(new TimeOnly(h, 0), 1d));

        var lines = File.ReadAllLines(sut.Write(volumes));

        Assert.Equal(24, lines.Length); // cabecera + 23
        Assert.DoesNotContain(lines, l => l.StartsWith("01:00"));
        Assert.Contains(lines, l => l.StartsWith("02:00"));
    }

    [Fact]
    public void Write_FormatsVolumeWithTwoDecimals()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = new[]
        {
            new HourlyVolume(new TimeOnly(23, 0), 100.5),
            new HourlyVolume(new TimeOnly(0, 0),  -20.0),
            new HourlyVolume(new TimeOnly(1, 0),  1234.567),
        }.Concat(Enumerable.Range(3, 21)
            .Select(i => new HourlyVolume(TimeOnly.FromTimeSpan(TimeSpan.FromHours(i)), 1.0)))
            .ToArray();

        var lines = File.ReadAllLines(sut.Write(volumes));

        Assert.Equal("23:00,100.50", lines[1]);
        Assert.Equal("00:00,-20.00", lines[2]);
        Assert.Equal("01:00,1234.57", lines[3]);
    }

    private CsvWriter CreateSut(DateTimeOffset fixedNow) =>
        new(_tempDir, new FixedTimeProvider(fixedNow), NullLogger<CsvWriter>.Instance);

    private static IReadOnlyList<HourlyVolume> BuildSampleVolumes() =>
        Enumerable.Range(0, 24)
            .Select(i => new HourlyVolume(
                TimeOnly.FromTimeSpan(TimeSpan.FromHours((23 + i) % 24)),
                i + 1))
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