using IntradayReport.Core.Domain;

namespace IntradayReport.Core.Services;

public interface ICsvWriter
{
    /// <summary>Escribe el CSV y devuelve la ruta absoluta del fichero generado.</summary>
    string Write(IReadOnlyList<HourlyVolume> volumes, DateTimeOffset extractTime);
}