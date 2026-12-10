using System;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace IntradayReport.Core.Configuration;

/// <summary>
/// Opciones de extracción: intervalo en minutos y carpeta de salida.
/// </summary>
public sealed record ExtractOptions(int IntervalMinutes, string OutputFolder)
{
    /// <summary>
    /// Construye las opciones aplicando prioridad CLI &gt; configuración.
    /// Valida primero el intervalo y después la carpeta; cualquier error es fail-fast.
    /// </summary>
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

    /// <summary>
    /// Lee el valor de una flag CLI usando el token inmediatamente posterior.
    /// Devuelve null si la flag no aparece o si aparece sin token posterior.
    /// </summary>
    private static string? ReadCliValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 < args.Length)
            {
                return args[i + 1];
            }

            return null;
        }

        return null;
    }

    /// <summary>
    /// Resuelve un valor con prioridad CLI &gt; configuración.
    /// Devuelve el valor y su origen ("CLI" o "config"), o (null, "none") si no existe.
    /// </summary>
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