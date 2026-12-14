namespace IntradayReport.Core.Domain;

public sealed record HourlyVolume(TimeOnly LocalTime, decimal Volume, string? Qualifier = null);