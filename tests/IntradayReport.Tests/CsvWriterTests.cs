using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using IntradayReport.Core.Domain;
using IntradayReport.Core.Services;
using Xunit;

namespace PowerPosition.Tests;

/// <summary>
/// Tests del escritor de CSV.
///
/// Reglas del README que se cubren aquí:
///  - Cabecera "Local Time,Volume" en la primera fila.
///  - Formato de hora HH:mm (24h, con ceros a la izquierda).
///  - Nombre PowerPosition_YYYYMMDD_HHMM.csv con la hora local de la extracción.
///  - Escritura en la carpeta configurada.
///  - Escritura atómica (fichero temporal + rename) para no dejar CSVs a medias
///    si el proceso se cae a mitad de escritura. Este test es opcional, pero
///    es la diferencia entre un CSV válido y uno corrupto en producción.
///
/// La hora de extracción se inyecta con TimeProvider (nativo en .NET 8+),
/// lo que permite fijar el "ahora" y verificar el nombre del fichero sin depender
/// del reloj real.
/// </summary>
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

    /// <summary>
    /// El CSV debe tener una cabecera literal "Local Time,Volume".
    /// </summary>
    [Fact]
    public void Write_ProducesExpectedHeader()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = BuildSampleVolumes();

        var path = sut.Write(volumes);
        var lines = File.ReadAllLines(path);

        lines[0].Should().Be("Local Time,Volume");
    }

    /// <summary>
    /// El CSV debe tener 24 filas de datos (una por hora) más la cabecera.
    /// Verificamos también que el formato de la columna de hora sea "HH:mm".
    /// </summary>
    [Fact]
    public void Write_Produces24DataRows_WithHHmmFormat()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = BuildSampleVolumes();

        var path = sut.Write(volumes);
        var lines = File.ReadAllLines(path);

        lines.Should().HaveCount(25);
        lines[1].Should().StartWith("23:00,");
        lines[2].Should().StartWith("00:00,");
        lines[24].Should().StartWith("22:00,");
    }

    /// <summary>
    /// El nombre del fichero debe seguir el patrón PowerPosition_YYYYMMDD_HHMM.csv
    /// usando la hora local de la extracción, no UTC.
    /// </summary>
    [Fact]
    public void Write_FilenameMatchesPattern_UsingLocalTime()
    {
        // Extracción a las 18:37 hora de Londres (BST, UTC+1) del 2015-01-04.
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var extractUtc = new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero);
        var extractLondon = TimeZoneInfo.ConvertTime(extractUtc, london);
        var sut = CreateSut(extractLondon);
        var volumes = BuildSampleVolumes();

        var path = sut.Write(volumes);

        Path.GetFileName(path).Should().Be("PowerPosition_20150104_1837.csv");
    }

    /// <summary>
    /// El fichero debe escribirse en la carpeta configurada, no en el CWD.
    /// </summary>
    [Fact]
    public void Write_UsesConfiguredFolder()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = BuildSampleVolumes();

        var path = sut.Write(volumes);

        Path.GetDirectoryName(path).Should().Be(_tempDir);
        File.Exists(path).Should().BeTrue();
    }

    /// <summary>
    /// La escritura debe ser atómica: no debe quedar ningún fichero temporal
    /// tras la operación. Si el proceso cae a mitad, el CSV "real" no existe
    /// (mejor no tener CSV que tener uno a medias).
    /// </summary>
    [Fact]
    public void Write_LeavesNoTempFilesBehind()
    {
        var sut = CreateSut(new DateTimeOffset(2015, 1, 4, 18, 37, 0, TimeSpan.Zero));
        var volumes = BuildSampleVolumes();

        sut.Write(volumes);

        var files = Directory.GetFiles(_tempDir);
        files.Should().HaveCount(1);
        Path.GetExtension(files[0]).Should().Be(".csv");
    }

    /// <summary>
    /// Día de fall-back: 25 filas. Las dos entradas 01:00 deben distinguirse
    /// con el qualifier ("01:00 BST" y "01:00 GMT"). Este test es la verificación
    /// directa de la decisión de diseño de visibilidad sobre formato.
    /// </summary>
    [Fact]
    public void Write_FallBackDay_EmitsTwoLabelledRows()
    {
        var sut = CreateSut(new DateTimeOffset(2026, 10, 25, 14, 37, 0, TimeSpan.Zero));
        var volumes = Enumerable.Range(0, 25)
            .Select(i => i switch
            {
                3 => new HourlyVolume(new TimeOnly(1, 0), 10d, "BST"),
                4 => new HourlyVolume(new TimeOnly(1, 0), 20d, "GMT"),
                _ => new HourlyVolume(TimeOnly.FromTimeSpan(TimeSpan.FromHours((23 + i) % 24)), 1d)
            })
            .ToArray();

        var path = sut.Write(volumes);
        var lines = File.ReadAllLines(path);

        lines.Should().HaveCount(26);          // cabecera + 25
        lines.Should().Contain("01:00 BST,10.00");
        lines.Should().Contain("01:00 GMT,20.00");
    }

    /// <summary>
    /// El volumen debe serializarse con exactamente 2 decimales, punto como separador,
    /// sin separador de miles. Este es el contrato con el trader.
    /// </summary>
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
            .Select(i => new HourlyVolume(
                TimeOnly.FromTimeSpan(TimeSpan.FromHours(i)),
                1.0))).ToArray();

        var path = sut.Write(volumes);
        var lines = File.ReadAllLines(path);

        lines[1].Should().Be("23:00,100.50");
        lines[2].Should().Be("00:00,-20.00");
        lines[3].Should().Be("01:00,1234.57");   // redondeo a 2 decimales
    }

    // ---------- Helpers ----------

    private CsvWriter CreateSut(DateTimeOffset fixedNow) =>
        new CsvWriter(
            _tempDir,
            new FixedTimeProvider(fixedNow),
            NullLogger<CsvWriter>.Instance);

    private static IReadOnlyList<HourlyVolume> BuildSampleVolumes() =>
        Enumerable.Range(0, 24)
            .Select(i => new HourlyVolume(TimeOnly.FromTimeSpan(TimeSpan.FromHours((23 + i) % 24)), i + 1))
            .ToArray();

    /// <summary>
    /// TimeProvider que devuelve siempre la misma hora. Es la forma limpia
    /// de testear código que depende del reloj sin tocar DateTime.Now.
    /// </summary>
    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone =>
            TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    }
}