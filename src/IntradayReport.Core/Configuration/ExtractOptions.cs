using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace IntradayReport.Core.Configuration;

public sealed record ExtractOptions(int IntervalMinutes, string OutputFolder)
{
    private const int MaxIntervalMinutes = 1_440; // one day in minutes
    public static ExtractOptions Parse(string[] args, IConfiguration config)
    {
        var (intervalRaw, intervalSource) = ResolveValue(
            args,
            "--interval-minutes",
            config,
            "Extract:IntervalMinutes");

        if (intervalRaw is null)
        {
            throw new InvalidOperationException(
                "Missing interval: provide --interval-minutes or Extract:IntervalMinutes.");
        }

        if (!int.TryParse(
                intervalRaw,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var intervalMinutes)
            || intervalMinutes <= 0)
        {
            throw new InvalidOperationException(
                $"Invalid interval value '{intervalRaw}' from {intervalSource}: must be an integer greater than 0.");
        }
        if (intervalMinutes > MaxIntervalMinutes)
        {
            throw new InvalidOperationException(
                $"Invalid interval value '{intervalRaw}' from {intervalSource}: must be <= {MaxIntervalMinutes} " +
                $"(PeriodicTimer cannot handle larger periods).");
        }

        var (outputRaw, outputSource) = ResolveValue(
            args,
            "--output-folder",
            config,
            "Extract:OutputFolder");

        if (outputRaw is null)
        {
            throw new InvalidOperationException(
                "Missing output folder: provide --output-folder or Extract:OutputFolder.");
        }

        if (string.IsNullOrWhiteSpace(outputRaw))
        {
            throw new InvalidOperationException(
                $"Invalid output folder value '{outputRaw}' from {outputSource}: must be non-empty and not whitespace.");
        }

        return new ExtractOptions(intervalMinutes, outputRaw);
    }

    private static string? ReadCliValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith(flag + "=", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Flag '{flag}' must be followed by a value separated by a space, not '='. Got: {args[i]}");
            }

            if (!string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Flag '{flag}' requires a value.");
            }

            return args[i + 1];
        }

        return null;
    }

    private static (string? Value, string Source) ResolveValue(
        string[] args,
        string cliFlag,
        IConfiguration config,
        string configKey)
    {
        var cliValue = ReadCliValue(args, cliFlag);
        if (cliValue is not null)
        {
            return (cliValue, "CLI");
        }

        var configValue = config[configKey];
        if (configValue is not null)
        {
            return (configValue, "config");
        }

        return (null, "none");
    }
}