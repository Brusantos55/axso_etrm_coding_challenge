using Microsoft.Extensions.Configuration;

namespace IntradayReport.Core.Configuration;

public sealed record ExtractOptions(int IntervalMinutes, string OutputFolder)
{
    public static ExtractOptions Parse(string[] args, IConfiguration config)
        => throw new NotImplementedException();
}