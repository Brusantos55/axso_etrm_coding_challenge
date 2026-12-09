namespace IntradayReport.Core.Domain;

/// <summary>
/// Volumen agregado para una hora local concreta del día operativo.
/// Qualifier solo se rellena en días de fall-back DST ("BST"/"GMT").
/// Volume es double sin redondear: la precisión de la DLL se preserva hasta el CSV.
/// </summary>
public sealed record HourlyVolume(TimeOnly LocalTime, double Volume, string? Qualifier = null);