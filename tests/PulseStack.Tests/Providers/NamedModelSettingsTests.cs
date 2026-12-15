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

public sealed class NamedModelSettingsTests
{
    [Fact]
    public void All_plugins_snapshot_common_settings()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        NamedModelOptions? captured = null;
        void Configure(NamedModelOptions model)
        {
            model.Id = "shared-model";
            model.Temperature = 0.3f;
            model.MaxOutputTokens = 4096;
            captured = model;
        }

        services.UseOpenAI(o => { o.ApiKey = "offline"; o.AddModel("OpenAI-research", Configure); });
        services.UseAzureOpenAI(o => { o.ApiKey = "offline"; o.Endpoint = "https://azure.invalid"; o.Deployment = "default"; o.AddModel("AzureOpenAI-research", Configure); });
        services.UseGemini(o => { o.ApiKey = "offline"; o.AddModel("Gemini-research", Configure); });
        services.UseGroq(o => { o.ApiKey = "offline"; o.AddModel("Groq-research", Configure); });
        services.UseOllama(o => { o.AddModel("Ollama-research", Configure); });
        services.UseOpenRouter(o => { o.ApiKey = "offline"; o.AddModel("OpenRouter-research", Configure); });
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        Assert.NotNull(captured);
        captured.Temperature = 1f;
        captured.MaxOutputTokens = 1;
        Assert.Equal(6, catalog.GetModels().Count);
        foreach (var registration in catalog.GetModels())
            Assert.Equal(new ModelExecutionSettings(0.3f, 4096), registration.Settings);
    }

    [Fact]
    public void Same_model_can_have_different_settings_and_unspecified_defaults()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenRouter(o =>
        {
            o.ApiKey = "offline";
            o.AddModel("research", m => { m.Id = "shared"; m.Temperature = 0.3f; m.MaxOutputTokens = 4096; });
            o.AddModel("extraction", m => { m.Id = "shared"; m.Temperature = 0f; m.MaxOutputTokens = 1024; });
            o.AddModel("default", m => m.Id = "shared");
        });
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        Assert.Equal(new ModelExecutionSettings(0.3f, 4096), catalog.Resolve("research").Settings);
        Assert.Equal(new ModelExecutionSettings(0f, 1024), catalog.Resolve("extraction").Settings);
        Assert.Equal(new ModelExecutionSettings(), catalog.Resolve("default").Settings);
    }

    [Fact]
    public void Invalid_settings_are_rejected_during_options_resolution()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOllama(o => o.AddModel("invalid", m => { m.Id = "shared"; m.MaxOutputTokens = 0; }));
        using var provider = services.BuildServiceProvider();
        Assert.Throws<ArgumentOutOfRangeException>(() => provider.GetRequiredService<INamedModelCatalog>());
    }

    [Fact]
    public void Legacy_registration_preserves_unspecified_settings()
    {
        var registration = new NamedModelRegistration("research", "OpenAI", "shared");
        Assert.Equal(new ModelExecutionSettings(), registration.Settings);
    }
}
