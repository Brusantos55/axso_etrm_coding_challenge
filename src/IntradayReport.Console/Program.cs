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

const string outputTemplate =
    "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}";
var logPath = Path.Combine(AppContext.BaseDirectory, "logs", "intradayreport-.log");

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .WriteTo.Console(outputTemplate: outputTemplate)
    .WriteTo.File(logPath, rollingInterval: RollingInterval.Day,
        outputTemplate: outputTemplate, shared: true)
    .CreateLogger();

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
            OutputFolder = Path.GetFullPath(options.OutputFolder, AppContext.BaseDirectory)
        };
    }
    catch (InvalidOperationException ex)
    {
        Log.Error(ex, "Configuration error.");
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    Directory.CreateDirectory(options.OutputFolder);

    var zone         = IntradayReportComposition.ResolveTimeZone();
    var timeProvider = IntradayReportComposition.CreateTimeProvider(zone);

    builder.Logging.ClearProviders();
    builder.Services.AddSerilog(lc =>
    {
        lc.ReadFrom.Configuration(builder.Configuration)
          .MinimumLevel.Information()
          .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
          .Enrich.FromLogContext()
          .WriteTo.Console(outputTemplate: outputTemplate)
          .WriteTo.File(logPath, rollingInterval: RollingInterval.Day,
              outputTemplate: outputTemplate, shared: true);
    });

        int maxAttempts;
    try
    {
        maxAttempts = builder.Configuration.GetValue<int?>("Extract:MaxAttempts")
                    ?? IntradayReportComposition.DefaultMaxAttempts;
    }
    catch (InvalidOperationException ex)
    {
        Log.Error(ex, "Invalid Extract:MaxAttempts value (not an integer).");
        Console.Error.WriteLine("Extract:MaxAttempts must be a valid integer.");
        return 1;
    }

    if (maxAttempts < 1)
    {
        Log.Error("Extract:MaxAttempts must be >= 1 (got {MaxAttempts}).", maxAttempts);
        Console.Error.WriteLine($"Extract:MaxAttempts must be >= 1 (got {maxAttempts}).");
        return 1;
    }

    builder.Services.AddSingleton(options);
    builder.Services.AddSingleton<TimeProvider>(timeProvider);

    builder.Services.AddSingleton<PowerPositionAggregator>(sp =>
        IntradayReportComposition.CreateAggregator(
            zone, 
            sp.GetRequiredService<ILoggerFactory>()));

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

    host.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("Startup")
        .LogInformation(
            "Startup configuration. OutputFolder={OutputFolder}, IntervalMinutes={IntervalMinutes}, TimeZone={TimeZone}, MaxAttempts={MaxAttempts}",
            options.OutputFolder, options.IntervalMinutes, zone.Id, maxAttempts);

    await host.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "Fatal startup error.");
    Console.Error.WriteLine($"Fatal startup error: {ex}");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}