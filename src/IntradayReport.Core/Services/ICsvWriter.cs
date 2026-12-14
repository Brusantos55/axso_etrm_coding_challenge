using IntradayReport.Core.Domain;

namespace IntradayReport.Core.Services;

public interface ICsvWriter
{
    string Write(IReadOnlyList<HourlyVolume> volumes, DateTimeOffset extractTime);
}