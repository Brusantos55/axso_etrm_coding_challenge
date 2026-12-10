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

// Construimos el host usando AppContext.BaseDirectory como content root,
// para que appsettings.json se resuelva junto al ejecutable (no al cwd).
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
}
catch (InvalidOperationException ex)
{
    // Sin stack trace: mensaje directo a stderr y código de salida != 0.
    Console.Error.WriteLine(ex.Message);
    return 1;
}

// --- 2) Preparar carpeta de salida (por si no existe) ---
Directory.CreateDirectory(options.OutputFolder);

// --- 3) Zona horaria compartida: TimeProvider y Aggregator usan London ---
var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
var timeProvider = new ZonedTimeProvider(london);

// --- 4) Serilog: configurado en código (los appsettings.Logging no aplican) ---
const string outputTemplate =
    "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}";

builder.Logging.ClearProviders(); // evita doble salida (Console por defecto + Serilog)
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

// --- 5) Singletons de infraestructura ---
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<TimeProvider>(timeProvider);
builder.Services.AddSingleton(new PowerPositionAggregator(london));

var maxAttempts = builder.Configuration.GetValue<int?>("Extract:MaxAttempts") ?? 5;

// ITradeService: Axpo.PowerService (dll externa, ctor sin params) envuelto por TradeService.
builder.Services.AddSingleton<ITradeService>(sp =>
{
    var logger = sp.GetRequiredService<ILogger<TradeService>>();
    return new TradeService(new Axpo.PowerService(), maxAttempts, ts => Task.Delay(ts), logger);
});

// ICsvWriter: escribe en OutputFolder usando el TimeProvider "London".
builder.Services.AddSingleton<ICsvWriter>(sp =>
{
    var logger = sp.GetRequiredService<ILogger<CsvWriter>>();
    return new CsvWriter(options.OutputFolder, timeProvider, logger);
});

// Extractor con todas sus dependencias resueltas por DI.
builder.Services.AddSingleton<PowerPositionExtractor>();

// --- 6) HostedService ---
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await host.RunAsync();
return 0;