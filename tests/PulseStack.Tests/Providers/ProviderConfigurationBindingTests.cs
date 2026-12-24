using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Providers.Groq.DependencyInjection;
using PulseStack.Providers.Groq.Options;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.OpenAI.Options;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class ProviderConfigurationBindingTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void Provider_options_bind_from_a_configuration_section()
    {
        var configuration = Config(
            ("PulseStack:Groq:ApiKey", "secret"),
            ("PulseStack:Groq:Model", "llama-test"));

        var services = new ServiceCollection();
        services.UseGroq(configuration.GetSection("PulseStack:Groq"));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<GroqOptions>>().Value;
        Assert.Equal("secret", options.ApiKey);
        Assert.Equal("llama-test", options.Model);
        Assert.Equal("https://api.groq.com/openai/v1", options.Endpoint);
    }

    [Fact]
    public void OpenAI_compatible_endpoint_binds_from_configuration()
    {
        var configuration = Config(
            ("Local:Endpoint", "http://localhost:1234/v1"),
            ("Local:Model", "local-model"));

        var services = new ServiceCollection();
        services.UseOpenAICompatible("Local", configuration.GetSection("Local"));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>().Get("Local");
        Assert.Equal("http://localhost:1234/v1", options.Endpoint);
        Assert.Equal("local-model", options.Model);
    }

    [Fact]
    public void Missing_configuration_fails_startup_validation()
    {
        var services = new ServiceCollection();
        services.UseGroq(Config().GetSection("PulseStack:Groq"));
        using var provider = services.BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());
        Assert.Contains("Groq ApiKey is required.", error.Failures);
    }

    [Fact]
    public void Valid_configuration_passes_startup_validation()
    {
        var services = new ServiceCollection();
        services.UseGroq(Config(("Groq:ApiKey", "secret")).GetSection("Groq"));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IStartupValidator>().Validate();
    }
}
