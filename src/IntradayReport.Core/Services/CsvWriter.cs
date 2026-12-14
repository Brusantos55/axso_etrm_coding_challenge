using System.Globalization;
using System.Text;
using IntradayReport.Core.Domain;
using Microsoft.Extensions.Logging;

namespace IntradayReport.Core.Services;

public sealed class CsvWriter : ICsvWriter
{
    private readonly string _outputFolder;
    private readonly ILogger<CsvWriter> _logger;

    public CsvWriter(string outputFolder, ILogger<CsvWriter> logger)
    {
        _outputFolder = outputFolder;
        _logger = logger;
    }

    public string Write(IReadOnlyList<HourlyVolume> volumes, DateTimeOffset extractTime)
    {
        var baseName = $"PowerPosition_{extractTime.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}";

        var outputFolder = Path.GetFullPath(_outputFolder);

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
            var volumeText = volume.Volume.ToString("0.######", CultureInfo.InvariantCulture);

            csv.AppendLine($"{localTime}{qualifier},{volumeText}");
        }

        try
        {
            Directory.CreateDirectory(outputFolder);
            File.WriteAllText(tempPath, csv.ToString(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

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