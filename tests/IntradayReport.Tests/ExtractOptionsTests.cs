using IntradayReport.Core.Configuration;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntradayReport.Tests;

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

        Assert.Equal(1, opts.IntervalMinutes);
        Assert.Equal("/from/cli", opts.OutputFolder);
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

        Assert.Equal(10, opts.IntervalMinutes);
        Assert.Equal("/from/config", opts.OutputFolder);
    }

    [Fact]
    public void Parse_MissingEverything_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        var ex = Assert.Throws<InvalidOperationException>(
            () => ExtractOptions.Parse(Array.Empty<string>(), config));

        Assert.Contains("interval", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
    
    [Fact]
    public void Parse_FlagWithoutValue_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Extract:IntervalMinutes"] = "10",   // hay config: antes se caía a ella en silencio
            ["Extract:OutputFolder"]    = "/out",
        });

        var ex = Assert.Throws<InvalidOperationException>(
            () => ExtractOptions.Parse(new[] { "--interval-minutes" }, config));
        Assert.Contains("requires a value", ex.Message);
    }

    [Fact]
    public void Parse_EqualsSyntax_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        var ex = Assert.Throws<InvalidOperationException>(
            () => ExtractOptions.Parse(new[] { "--interval-minutes=5" }, config));
        Assert.Contains("not '='", ex.Message);
    }

    [Fact]
    public void Parse_IntervalAboveTimerLimit_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>());
        var args = new[] { "--interval-minutes", "1441", "--output-folder", "out" };

        var ex = Assert.Throws<InvalidOperationException>(
            () => ExtractOptions.Parse(args, config));

        Assert.Contains("1440", ex.Message);
        Assert.Contains("1441", ex.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    public void Parse_InvalidInterval_Throws(string raw)
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        Assert.Throws<InvalidOperationException>(
            () => ExtractOptions.Parse(new[] { "--interval-minutes", raw }, config));
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> data) =>
        new ConfigurationBuilder().AddInMemoryCollection(data).Build();
}