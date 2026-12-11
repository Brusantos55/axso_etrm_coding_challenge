namespace IntradayReport.Core.Domain;

public sealed record HourlyVolume(TimeOnly LocalTime, double Volume, string? Qualifier = null);