using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenRouter.Factories;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class OpenRouterConfiguredFactoryTests
{
    private static OpenRouterChatClientFactory CreateFactory() =>
        new(Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
        {
            ApiKey = "offline-test-key"
        }));

    [Theory]
    [InlineData("Other", 1)]
    [InlineData("OpenRouter", 2)]
    public void Unsupported_owner_or_version_is_rejected(string owner, int version)
    {
        var factory = CreateFactory();
        var configuration = new ProviderModelConfiguration(owner, version, """{"allowFallbacks":false}""");
        Assert.Throws<NotSupportedException>(() => factory.Create("openai/test-model", configuration));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"unknown\":true}")]
    [InlineData("{\"allowFallbacks\":null}")]
    [InlineData("{\"allowFallbacks\":1}")]
    [InlineData("{\"allowFallbacks\":\"false\"}")]
    [InlineData("{\"allowFallbacks\":true,\"allowFallbacks\":false}")]
    [InlineData("{\"allowFallbacks\":true,\"unknown\":false}")]
    public void Invalid_payload_is_rejected(string payload)
    {
        var factory = CreateFactory();
        var configuration = new ProviderModelConfiguration("OpenRouter", 1, payload);
        Assert.Throws<ArgumentException>(() => factory.Create("openai/test-model", configuration));
    }

    [Theory]
    [InlineData("{\"allowFallbacks\":true}")]
    [InlineData("{\"allowFallbacks\":false}")]
    public void Supported_configuration_can_be_realized(string payload)
    {
        IConfiguredChatClientFactory factory = CreateFactory();
        using var configured = factory.Create("openai/test-model",
            new ProviderModelConfiguration("OpenRouter", 1, payload));
        using var legacy = factory.Create("openai/test-model");
        Assert.NotSame(configured, legacy);
    }
}
