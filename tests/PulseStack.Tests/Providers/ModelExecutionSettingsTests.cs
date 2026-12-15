using PulseStack.Abstractions.Models;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class ModelExecutionSettingsTests
{
    [Fact]
    public void Unspecified_settings_remain_unspecified()
    {
        var settings = new ModelExecutionSettings();
        Assert.Null(settings.Temperature);
        Assert.Null(settings.MaxOutputTokens);
    }

    [Theory]
    [InlineData(0f, 1)]
    [InlineData(0.3f, 4096)]
    [InlineData(2f, 1024)]
    public void Valid_settings_are_preserved(float temperature, int tokens)
    {
        var settings = new ModelExecutionSettings(temperature, tokens);
        Assert.Equal(temperature, settings.Temperature);
        Assert.Equal(tokens, settings.MaxOutputTokens);
        Assert.Equal(settings, new ModelExecutionSettings(temperature, tokens));
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Invalid_temperature_is_rejected(float temperature)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelExecutionSettings(temperature));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Nonpositive_output_limit_is_rejected(int tokens)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelExecutionSettings(maxOutputTokens: tokens));
    }
}
