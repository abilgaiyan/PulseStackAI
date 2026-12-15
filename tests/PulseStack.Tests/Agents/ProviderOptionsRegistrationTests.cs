using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.OpenAI.Options;
using PulseStack.Providers.AzureOpenAI.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.Options;
using PulseStack.Providers.Groq.DependencyInjection;
using PulseStack.Providers.Groq.Options;
using PulseStack.Providers.Ollama.DependencyInjection;
using PulseStack.Providers.Ollama.Options;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ProviderOptionsRegistrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenAI_preserves_configuration(bool typed)
    {
        var services = new ServiceCollection();
        if (typed)
            services.UseOpenAI(o => { o.ApiKey = "offline"; o.Model = "custom"; });
        else
            services.UseOpenAI("offline");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OpenAIOptions>>().Value;
        Assert.Equal("offline", options.ApiKey);
        Assert.Equal(typed ? "custom" : "gpt-4o-mini", options.Model);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Azure_preserves_configuration(bool typed)
    {
        var services = new ServiceCollection();
        if (typed)
            services.UseAzureOpenAI(o =>
            {
                o.ApiKey = "offline";
                o.Endpoint = "https://azure.invalid";
                o.Deployment = "deployment";
                o.AvailableDeployments = ["other"];
            });
        else
            services.UseAzureOpenAI("https://azure.invalid", "offline", "deployment");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<AzureOpenAIOptions>>().Value;
        Assert.Equal("offline", options.ApiKey);
        Assert.Equal("https://azure.invalid", options.Endpoint);
        Assert.Equal("deployment", options.Deployment);
        Assert.Equal(typed, options.AvailableDeployments.Contains("other"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Groq_preserves_configuration(bool typed)
    {
        var services = new ServiceCollection();
        if (typed)
            services.UseGroq(o =>
            {
                o.ApiKey = "offline";
                o.Model = "custom";
                o.Endpoint = "https://groq.invalid";
            });
        else
            services.UseGroq("offline");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<GroqOptions>>().Value;
        Assert.Equal("offline", options.ApiKey);
        Assert.Equal(typed ? "custom" : "llama-3.3-70b-versatile", options.Model);
        Assert.Equal(typed ? "https://groq.invalid" : "https://api.groq.com/openai/v1", options.Endpoint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ollama_preserves_keyless_configuration(bool typed)
    {
        var services = new ServiceCollection();
        if (typed)
            services.UseOllama(o => { o.Endpoint = "http://localhost:11434"; o.Model = "custom"; });
        else
            services.UseOllama("http://localhost:11434", "custom");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OllamaOptions>>().Value;
        Assert.Equal("http://localhost:11434", options.Endpoint);
        Assert.Equal("custom", options.Model);
        Assert.Equal(string.Empty, options.ApiKey);
    }
}
