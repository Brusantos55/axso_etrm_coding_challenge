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
        // Inicio operativo: 23:00 local del día anterior a tradeDate, expresado en UTC.
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.AddDays(-1).ToDateTime(new TimeOnly(23, 0)), _timeZone);

        // Fin operativo: 23:00 local de tradeDate, expresado en UTC.
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(
            tradeDate.ToDateTime(new TimeOnly(23, 0)), _timeZone);

        // Número real de horas entre inicio y fin: 23 (spring-forward), 24 (normal) o 25 (fall-back).
        var bucketCount = (int)(endUtc - startUtc).TotalHours;

        // Acumulador por índice de período (0 = período 1, ..., N-1 = período N).
        var volumes = new double[bucketCount];
        foreach (var trade in trades)
        {
            foreach (var period in trade.Periods)
            {
                var index = period.Period - 1;

                // Solo períodos dentro de 1..N aportan; el resto se ignoran sin lanzar.
                if (index >= 0 && index < bucketCount)
                    volumes[index] += period.Volume;
            }
        }

        var result = new List<HourlyVolume>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            // Instante UTC de la hora i y su etiqueta local en la zona configurada.
            // En spring-forward la hora 02:00 local (Madrid) no existe, así que el bucket
            // simplemente no se genera: la secuencia local salta de 01:00 a 03:00 y la
            // longitud total es 23. La propia longitud (≠ 24) es la señal del gap DST.
            var instantUtc = startUtc.AddHours(i);
            var local = TimeZoneInfo.ConvertTimeFromUtc(instantUtc, _timeZone);

            // En fall-back la hora 02:00 local (Madrid) aparece dos veces. Se distinguen
            // por Qualifier: primera = hora de verano (CEST/BST), segunda = hora estándar
            // (CET/GMT). Resto de horas: Qualifier = null.
            string? qualifier = null;
            if (_timeZone.IsAmbiguousTime(local))
            {
                var isDaylight = _timeZone.GetUtcOffset(instantUtc) != _timeZone.BaseUtcOffset;
                qualifier = isDaylight ? GetDaylightAbbreviation() : GetStandardAbbreviation();
            }

            // Volumen entero: 0 decimales, redondeo "away from zero" (predecible para negativos).
            var volume = Math.Round(volumes[i], MidpointRounding.AwayFromZero);

            result.Add(new HourlyVolume(TimeOnly.FromDateTime(local), volume, qualifier));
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