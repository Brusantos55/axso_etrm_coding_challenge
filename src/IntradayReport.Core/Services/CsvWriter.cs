using IntradayReport.Core.Domain;
using Microsoft.Extensions.Logging;

namespace IntradayReport.Core.Services;

public sealed class CsvWriter : ICsvWriter
{
    private readonly string _outputFolder;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CsvWriter> _logger;

    public CsvWriter(string outputFolder, TimeProvider timeProvider, ILogger<CsvWriter> logger)
    {
        _outputFolder = outputFolder;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public string Write(IReadOnlyList<HourlyVolume> volumes)
        => throw new NotImplementedException();
}