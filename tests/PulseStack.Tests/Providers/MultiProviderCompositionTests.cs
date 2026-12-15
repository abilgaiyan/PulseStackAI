using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Providers;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.DependencyInjection;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Providers.Gemini.DependencyInjection;
using PulseStack.Providers.Groq.DependencyInjection;
using PulseStack.Providers.Ollama.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class MultiProviderCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void All_providers_compose_independently(bool coreFirst)
    {
        var services = new ServiceCollection();
        if (coreFirst)
            services.AddPulseStack();

        services.UseOpenAI("offline", "gpt-4o-mini");
        services.UseAzureOpenAI("https://test-resource.openai.azure.com/", "offline", "gpt-4o-mini");
        services.UseOpenRouter("offline", "openai/gpt-4.1-mini");
        services.UseGemini("offline", "gemini-2.5-flash");
        services.UseGroq("offline", "llama-3.3-70b-versatile");
        services.UseOllama("http://localhost:11434", "llama3");
        services.UseOpenAI(o => o.AvailableModels = ["gpt-4o-mini", "gpt-4.1"]);
        if (!coreFirst)
            services.AddPulseStack();

        using var provider = services.BuildServiceProvider();
        var registrations = provider.GetServices<ChatClientFactoryRegistration>().ToArray();
        Assert.Equal(6, registrations.Length);
        Assert.Equal(6, provider.GetServices<IModelCatalogSource>().Count());
        var resolver = provider.GetRequiredService<IProviderResolver>();
        var catalog = provider.GetRequiredService<IModelCatalog>();
        var models = new (string Provider, string Model)[]
        {
            ("OpenAI", "gpt-4o-mini"),
            ("AzureOpenAI", "gpt-4o-mini"),
            ("OpenRouter", "openai/gpt-4.1-mini"),
            ("Gemini", "gemini-2.5-flash"),
            ("Groq", "llama-3.3-70b-versatile"),
            ("Ollama", "llama3")
        };

        Assert.Equal(7, catalog.GetModels().Count);
        Assert.True(catalog.Contains("OpenAI", "gpt-4.1"));
        Assert.False(catalog.Contains("AzureOpenAI", "gpt-4.1"));
        foreach (var (name, model) in models)
        {
            var factory = resolver.Resolve(name);
            Assert.Same(registrations.Single(r => r.Provider == name).Factory, factory);
            Assert.Same(factory, resolver.Resolve(name.ToLowerInvariant()));
            Assert.True(catalog.Contains(name, model));
            using var client = factory.Create(model);
            Assert.NotNull(client);
        }

        Assert.Throws<InvalidOperationException>(() => resolver.Resolve("Missing"));
    }
}
