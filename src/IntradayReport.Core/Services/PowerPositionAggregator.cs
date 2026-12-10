using System;
using System.Collections.Generic;
using Axpo;
using IntradayReport.Core.Domain;

namespace IntradayReport.Core.Services;

/// <summary>
/// Agrega los períodos de varios PowerTrade en filas horarias del día operativo local.
/// Pensado para zonas con DST (Europe/Madrid, Europe/London, …):
///  - Día normal: 24 filas.
///  - Spring-forward: 23 filas (la hora local 02:00 en Madrid / 01:00 en Londres no existe).
///  - Fall-back: 25 filas (la hora local 02:00 en Madrid / 01:00 en Londres aparece dos veces,
///    y se distinguen por <see cref="HourlyVolume.Qualifier"/>: CEST/CET o BST/GMT).
/// </summary>
public sealed class PowerPositionAggregator
{
    private readonly TimeZoneInfo _timeZone;

    /// <summary>
    /// Guarda la zona horaria usada para etiquetar las horas locales y resolver DST.
    /// </summary>
    public PowerPositionAggregator(TimeZoneInfo timeZone)
    {
        _timeZone = timeZone;
    }

    /// <summary>
    /// Suma los volúmenes por índice de período y devuelve una fila por hora local
    /// entre las 23:00 del día anterior y las 23:00 del día indicado (23/24/25 filas).
    /// El volumen se redondea a entero (0 decimales); la hora local se expone como
    /// <see cref="TimeOnly"/>, que se formatea como HH:mm al serializarse.
    /// </summary>
    public IReadOnlyList<HourlyVolume> Aggregate(IEnumerable<PowerTrade> trades, DateOnly tradeDate)
    {
        // Inicio operativo: 23:00 local del día anterior a tradeDate, en UTC.
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.AddDays(-1).ToDateTime(new TimeOnly(23, 0)), _timeZone);

        // Fin operativo: 23:00 local de tradeDate, en UTC.
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.ToDateTime(new TimeOnly(23, 0)), _timeZone);

        // 23, 24 o 25 horas según el salto DST.
        var bucketCount = (int)(endUtc - startUtc).TotalHours;

        var volumes = new double[bucketCount];
        foreach (var trade in trades)
        {
            foreach (var period in trade.Periods)
            {
                var index = period.Period - 1;
                if (index >= 0 && index < bucketCount)
                    volumes[index] += period.Volume;
            }
        }

        // 1ª pasada: instante UTC → hora local de pared (TimeOnly).
        var localTimes = new TimeOnly[bucketCount];
        for (var i = 0; i < bucketCount; i++)
        {
            var instantUtc = startUtc.AddHours(i);
            var local = TimeZoneInfo.ConvertTimeFromUtc(instantUtc, _timeZone);
            localTimes[i] = TimeOnly.FromDateTime(local);
        }

        // 2ª pasada: contar ocurrencias para saber si hay hora repetida.
        var occurrences = new Dictionary<TimeOnly, int>();
        foreach (var lt in localTimes)
            occurrences[lt] = occurrences.GetValueOrDefault(lt) + 1;

        // 3ª pasada: construir filas; horas repetidas → "A", "B", …
        var seen = new Dictionary<TimeOnly, int>();
        var result = new List<HourlyVolume>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            string? qualifier = null;
            if (occurrences[localTimes[i]] > 1)
            {
                var idx = seen.GetValueOrDefault(localTimes[i]);
                qualifier = ((char)('A' + idx)).ToString();      // A, B, C…
                seen[localTimes[i]] = idx + 1;
            }

            var volume = Math.Round(volumes[i], MidpointRounding.AwayFromZero);
            result.Add(new HourlyVolume(localTimes[i], volume, qualifier));
        }

        return result;
    }

    /// <summary>
    /// Abreviatura de la hora de verano según el offset base de la zona:
    /// CEST para España (UTC+1 base), BST para Reino Unido (UTC+0 base), etc.
    /// </summary>
    private string GetDaylightAbbreviation() => (int)_timeZone.BaseUtcOffset.TotalHours switch
    {
        0 => "BST",   // Europe/London
        1 => "CEST",  // Europe/Madrid
        2 => "EEST",  // Europe/Athens
        _ => "DST",
    };

    /// <summary>
    /// Abreviatura de la hora estándar según el offset base de la zona:
    /// CET para España, GMT para Reino Unido, etc.
    /// </summary>
    private string GetStandardAbbreviation() => (int)_timeZone.BaseUtcOffset.TotalHours switch
    {
        0 => "GMT",   // Europe/London
        1 => "CET",   // Europe/Madrid
        2 => "EET",   // Europe/Athens
        _ => "STD",
    };
}