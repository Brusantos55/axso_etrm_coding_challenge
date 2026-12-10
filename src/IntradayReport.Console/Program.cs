using IntradayReport.Core.Configuration;
using IntradayReport.Core.Services;
using IntradayReport.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Axpo;

// Mismo wiring que el Worker; la única diferencia es que aquí el
// BackgroundService se sirve desde el fichero enlazado Worker.cs.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

ExtractOptions options;
try
{
    options = ExtractOptions.Parse(args, builder.Configuration);
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

Directory.CreateDirectory(options.OutputFolder);

var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
var timeProvider = new ZonedTimeProvider(london);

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
          path: "logs/intradayreport-.log",
          rollingInterval: RollingInterval.Day,
          outputTemplate: outputTemplate);
});

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<TimeProvider>(timeProvider);
builder.Services.AddSingleton(new PowerPositionAggregator(london));

var maxAttempts = builder.Configuration.GetValue<int?>("Extract:MaxAttempts") ?? 5;

builder.Services.AddSingleton<ITradeService>(sp =>
{
    var logger = sp.GetRequiredService<ILogger<TradeService>>();
    return new TradeService(new Axpo.PowerService(), maxAttempts, ts => Task.Delay(ts), logger);
});

builder.Services.AddSingleton<ICsvWriter>(sp =>
{
    var logger = sp.GetRequiredService<ILogger<CsvWriter>>();
    return new CsvWriter(options.OutputFolder, timeProvider, logger);
});

builder.Services.AddSingleton<PowerPositionExtractor>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await host.RunAsync();
return 0;