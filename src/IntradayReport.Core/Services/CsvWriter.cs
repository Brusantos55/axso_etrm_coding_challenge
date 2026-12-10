using System;
using System.Globalization;
using System.IO;
using System.Text;
using IntradayReport.Core.Domain;
using Microsoft.Extensions.Logging;

namespace IntradayReport.Core.Services;

public sealed class CsvWriter : ICsvWriter
{
    private readonly string _outputFolder;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CsvWriter> _logger;

    /// <summary>
    /// Guarda carpeta de salida, proveedor de tiempo (para el nombre del fichero)
    /// y logger (para dejar una única traza con la ruta final).
    /// </summary>
    public CsvWriter(string outputFolder, TimeProvider timeProvider, ILogger<CsvWriter> logger)
    {
        _outputFolder = outputFolder;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Construye el CSV en memoria (cabecera + filas en el orden recibido), lo escribe
    /// primero a un .tmp de la misma carpeta y lo mueve al .csv final para que la
    /// escritura sea atómica. Devuelve la ruta completa del CSV generado.
    /// Formato de volumen: 2 decimales con punto, InvariantCulture (ver nota de conflicto).
    /// </summary>
    public string Write(IReadOnlyList<HourlyVolume> volumes)
    {
        var localNow = _timeProvider.GetLocalNow();
        var baseName = $"PowerPosition_{localNow.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}";

        var outputFolder = Path.GetFullPath(_outputFolder);

        // Resolver colisión: PowerPosition_yyyyMMdd_HHmm.csv, _1.csv, _2.csv, ...
        var finalPath = Path.Combine(outputFolder, baseName + ".csv");
        for (var suffix = 1; File.Exists(finalPath); suffix++)
            finalPath = Path.Combine(outputFolder, $"{baseName}_{suffix}.csv");

        var tempPath = Path.Combine(outputFolder, Guid.NewGuid().ToString("N") + ".tmp");

        var csv = new StringBuilder();
        csv.AppendLine("Local Time,Volume");

        foreach (var volume in volumes)
        {
            var localTime  = volume.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture);
            var qualifier  = volume.Qualifier is null ? string.Empty : " " + volume.Qualifier;
            var volumeText = volume.Volume.ToString("0.00", CultureInfo.InvariantCulture);

            csv.AppendLine($"{localTime}{qualifier},{volumeText}");
        }

        try
        {
            File.WriteAllText(tempPath, csv.ToString(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            // overwrite:false explícito: si dos procesos compiten por el mismo nombre,
            // uno falla con IOException en lugar de pisar el fichero del otro.
            File.Move(tempPath, finalPath, overwrite: false);

            _logger.LogInformation("CSV written to {Path}", finalPath);
            return finalPath;
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}