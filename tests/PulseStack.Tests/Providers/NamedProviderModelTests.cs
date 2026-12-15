using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Models;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.DependencyInjection;
using PulseStack.Providers.Gemini.DependencyInjection;
using PulseStack.Providers.Groq.DependencyInjection;
using PulseStack.Providers.Ollama.DependencyInjection;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class NamedProviderModelTests
{
    [Fact]
    public void All_plugins_supply_named_models_and_preserve_default_models()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o => { o.ApiKey = "offline"; o.AddModel("OpenAI-research", m => m.Id = "research-model"); });
        services.UseAzureOpenAI(o => { o.ApiKey = "offline"; o.Endpoint = "https://azure.invalid"; o.Deployment = "default"; o.AddModel("AzureOpenAI-research", m => m.Id = "research-model"); });
        services.UseGemini(o => { o.ApiKey = "offline"; o.AddModel("Gemini-research", m => m.Id = "research-model"); });
        services.UseGroq(o => { o.ApiKey = "offline"; o.AddModel("Groq-research", m => m.Id = "research-model"); });
        services.UseOllama(o => { o.AddModel("Ollama-research", m => m.Id = "research-model"); });
        services.UseOpenRouter(o => { o.ApiKey = "offline"; o.AddModel("OpenRouter-research", m => m.Id = "research-model"); });
        using var provider = services.BuildServiceProvider();
        var named = provider.GetRequiredService<INamedModelCatalog>();
        var models = provider.GetRequiredService<IModelCatalog>();
        Assert.Equal(6, named.GetModels().Count);
        foreach (var name in new[] { "OpenAI", "AzureOpenAI", "Gemini", "Groq", "Ollama", "OpenRouter" })
        {
            var registration = named.Resolve(name + "-research");
            Assert.Equal(name, registration.Provider);
            Assert.Equal("research-model", registration.Model);
            Assert.True(models.Contains(name, registration.Model));
        }
        Assert.Equal(12, models.GetModels().Count);
    }

    [Fact]
    public void Duplicate_names_across_plugins_fail_catalog_resolution()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o => { o.ApiKey = "offline"; o.AddModel("research", m => m.Id = "one"); });
        services.UseOllama(o => o.AddModel("RESEARCH", m => m.Id = "two"));
        using var provider = services.BuildServiceProvider();
        Assert.Throws<ArgumentException>(() => provider.GetRequiredService<INamedModelCatalog>());
    }

    [Fact]
    public void Repeated_plugin_configuration_preserves_distinct_aliases()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o => { o.ApiKey = "offline"; o.AddModel("research", m => m.Id = "same"); });
        services.UseOpenAI(o => o.AddModel("extraction", m => m.Id = "same"));
        using var provider = services.BuildServiceProvider();
        Assert.Equal(2, provider.GetRequiredService<INamedModelCatalog>().GetModels().Count);
        Assert.Equal(2, provider.GetRequiredService<IModelCatalog>().GetModels().Count);
    }
}
