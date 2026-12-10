namespace IntradayReport.Core.Services;

/// <summary>
/// TimeProvider que fija una zona horaria concreta como LocalTimeZone.
/// Se usa para que cualquier dependencia que pregunte por la zona local
/// (p. ej. CsvWriter al formatear timestamps) use la zona de Londres,
/// independientemente de la zona del servidor donde corra el host.
/// </summary>
public sealed class ZonedTimeProvider(TimeZoneInfo zone) : TimeProvider
{
    // Sobrescribe la zona "local" que por defecto devuelve TimeZoneInfo.Local.
    public override TimeZoneInfo LocalTimeZone => zone;
}