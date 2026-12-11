using IntradayReport.Core.Composition;
using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;
using IntradayReport.Worker;
using Serilog;
using Serilog.Events;

// ContentRoot = carpeta del ejecutable: appsettings.json se resuelve ahí, no en cwd.
try
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory
    });

    // --- 1) Opciones: parsear y abortar limpio si son inválidas ---
    ExtractOptions options;
    try
    {
        options = ExtractOptions.Parse(args, builder.Configuration);
        options = options with
            {
                OutputFolder = Path.GetFullPath(
                    options.OutputFolder, AppContext.BaseDirectory
                )
            };
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    Directory.CreateDirectory(options.OutputFolder);

    // --- 2) Zona + TimeProvider + Aggregator (vía factoría de Core, sin ver Axpo) ---
    var zone = IntradayReportComposition.ResolveTimeZone();
    var timeProvider = IntradayReportComposition.CreateTimeProvider(zone);
    var aggregator = IntradayReportComposition.CreateAggregator(zone);

    // --- 3) Serilog en código (Console + File con {Properties:j} para ver ExtractId) ---
    const string outputTemplate =
        "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}";

    builder.Logging.ClearProviders(); // evita doble salida Console por defecto + Serilog
    builder.Services.AddSerilog(lc =>
    {
        lc.MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
        .Enrich.FromLogContext()
        .WriteTo.Console(outputTemplate: outputTemplate)
        .WriteTo.File(
            path: Path.Combine(AppContext.BaseDirectory, "logs", "intradayreport-.log"),
            rollingInterval: RollingInterval.Day,
            outputTemplate: outputTemplate);
    });

    // --- 4) Singletons (instanciados por IntradayReportComposition) ---
    var maxAttempts = builder.Configuration.GetValue<int?>("Extract:MaxAttempts")
                    ?? IntradayReportComposition.DefaultMaxAttempts;

    builder.Services.AddSingleton(options);
    builder.Services.AddSingleton<TimeProvider>(timeProvider);
    builder.Services.AddSingleton<PowerPositionAggregator>(aggregator);

    builder.Services.AddSingleton<ITradeService>(sp =>
        IntradayReportComposition.CreateTradeService(
            maxAttempts,
            sp.GetRequiredService<ILoggerFactory>()));

    builder.Services.AddSingleton<ICsvWriter>(sp =>
        IntradayReportComposition.CreateCsvWriter(
            options.OutputFolder,
            sp.GetRequiredService<ILoggerFactory>()));

    builder.Services.AddSingleton<PowerPositionExtractor>(sp =>
        IntradayReportComposition.CreateExtractor(
            sp.GetRequiredService<ITradeService>(),
            sp.GetRequiredService<PowerPositionAggregator>(),
            sp.GetRequiredService<ICsvWriter>(),
            sp.GetRequiredService<ILoggerFactory>()));

    builder.Services.AddHostedService<Worker>();

    var host = builder.Build();
    await host.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Fatal startup error: {ex}");
    return 1;
}