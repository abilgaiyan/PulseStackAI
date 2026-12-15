using System.Text.Json;
using PulseStack.Abstractions.Models;
using Xunit;

namespace PulseStack.Tests.Assets;

public sealed class ProviderModelConfigurationTests
{
    [Fact]
    public void Configuration_preserves_owner_version_and_payload()
    {
        const string payload = """{"allowFallbacks":false}""";
        var configuration = new ProviderModelConfiguration("OpenRouter", 1, payload);
        Assert.Equal("OpenRouter", configuration.Provider);
        Assert.Equal(1, configuration.Version);
        Assert.Equal(payload, configuration.Payload);
        Assert.Equal(configuration, new ProviderModelConfiguration("OpenRouter", 1, payload));
        Assert.NotEqual(configuration, new ProviderModelConfiguration("OpenRouter", 2, payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Blank_owner_is_rejected(string provider)
    {
        Assert.Throws<ArgumentException>(() => new ProviderModelConfiguration(provider, 1, "{}"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Nonpositive_version_is_rejected(int version)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProviderModelConfiguration("OpenRouter", version, "{}"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("true")]
    [InlineData("42")]
    public void Nonobject_payload_is_rejected(string payload)
    {
        Assert.Throws<ArgumentException>(() => new ProviderModelConfiguration("OpenRouter", 1, payload));
    }

    [Fact]
    public void Malformed_payload_is_rejected()
    {
        Assert.ThrowsAny<JsonException>(() => new ProviderModelConfiguration("OpenRouter", 1, "{"));
    }
}
