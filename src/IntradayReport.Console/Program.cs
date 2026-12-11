using IntradayReport.Core.Composition;
using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;
using IntradayReport.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;

// Mismo wiring que el Worker. Worker.cs se sirve desde el fichero enlazado
// en IntradayReport.Console.csproj (<Compile Include="..\Worker.cs" />).
try
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory
    });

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

    var zone = IntradayReportComposition.ResolveTimeZone();
    var timeProvider = IntradayReportComposition.CreateTimeProvider(zone);
    var aggregator = IntradayReportComposition.CreateAggregator(zone);

    const string outputTemplate =
        "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}";

    builder.Logging.ClearProviders();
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