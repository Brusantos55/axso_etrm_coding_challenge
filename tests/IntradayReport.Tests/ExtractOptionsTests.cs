using FluentAssertions;
using IntradayReport.Core.Configuration;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntradayReport.Tests;

/// <summary>
/// Tests del parser de opciones (--interval-minutes, --output-folder).
/// Prioridad: CLI &gt; appsettings.json. Sin CLI y sin config → error explícito
/// al arrancar (fail-fast, no fallback silencioso a un default inseguro).
/// </summary>
public class ExtractOptionsTests
{
    [Fact]
    public void Parse_CliArgsOverrideConfig()
    {
        var config = BuildConfig(new()
        {
            ["Extract:IntervalMinutes"] = "10",
            ["Extract:OutputFolder"] = "/from/config",
        });

        var opts = ExtractOptions.Parse(
            new[] { "--interval-minutes", "1", "--output-folder", "/from/cli" },
            config);

        opts.IntervalMinutes.Should().Be(1);
        opts.OutputFolder.Should().Be("/from/cli");
    }

    [Fact]
    public void Parse_FallsBackToConfig_WhenCliAbsent()
    {
        var config = BuildConfig(new()
        {
            ["Extract:IntervalMinutes"] = "10",
            ["Extract:OutputFolder"] = "/from/config",
        });

        var opts = ExtractOptions.Parse(Array.Empty<string>(), config);

        opts.IntervalMinutes.Should().Be(10);
        opts.OutputFolder.Should().Be("/from/config");
    }

    [Fact]
    public void Parse_MissingEverything_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        var act = () => ExtractOptions.Parse(Array.Empty<string>(), config);

        act.Should().Throw<InvalidOperationException>()
           .WithMessage("*interval*");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    public void Parse_InvalidInterval_Throws(string raw)
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        var act = () => ExtractOptions.Parse(
            new[] { "--interval-minutes", raw }, config);

        act.Should().Throw<InvalidOperationException>();
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> data) =>
        new ConfigurationBuilder().AddInMemoryCollection(data).Build();
}