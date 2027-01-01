using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Core.Chat;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.OpenAI.Options;
using PulseStack.Providers.AzureOpenAI.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.Options;
using PulseStack.Providers.Groq.DependencyInjection;
using PulseStack.Providers.Groq.Options;
using PulseStack.Providers.Ollama.DependencyInjection;
using PulseStack.Providers.Ollama.Options;
using PulseStack.Providers.Claude.DependencyInjection;
using PulseStack.Providers.Claude.Options;
using PulseStack.Providers.Gemini.DependencyInjection;
using PulseStack.Providers.Gemini.Options;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class ProviderRegistrationValidationTests
{
    [Theory]
    [InlineData("OpenAI")]
    [InlineData("AzureOpenAI")]
    [InlineData("Groq")]
    [InlineData("Ollama")]
    [InlineData("Gemini")]
    [InlineData("OpenRouter")]
    [InlineData("Claude")]
    public void Invalid_options_fail_on_resolution(string name)
    {
        var services = new ServiceCollection();
        Register(services, name, false);
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => ResolveOptions(provider, name));
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("AzureOpenAI")]
    [InlineData("Groq")]
    [InlineData("Ollama")]
    [InlineData("Gemini")]
    [InlineData("OpenRouter")]
    [InlineData("Claude")]
    public void Repeated_registration_resolves_one_factory(string name)
    {
        var services = new ServiceCollection();
        Register(services, name, false);
        Register(services, name, true);
        using var provider = services.BuildServiceProvider();
        ResolveOptions(provider, name);
        var registration = Assert.Single(provider.GetServices<ChatClientFactoryRegistration>());
        Assert.Equal(name, registration.Provider);
        Assert.Single(provider.GetServices<IModelCatalogSource>());
        var registry = new ChatClientFactoryRegistry([registration]);
        Assert.Same(registration.Factory, registry.Resolve(name));
    }

    private static void Register(IServiceCollection services, string name, bool valid)
    {
        switch (name)
        {
            case "OpenAI": services.UseOpenAI(o => { o.ApiKey = valid ? "offline" : " ";  }); break;
            case "AzureOpenAI": services.UseAzureOpenAI(o => { o.ApiKey = valid ? "offline" : " "; o.Endpoint = "https://azure.invalid"; o.Deployment = "deployment"; }); break;
            case "Groq": services.UseGroq(o => { o.ApiKey = valid ? "offline" : " ";  }); break;
            case "Ollama": services.UseOllama(o => { o.Model = valid ? "model" : " ";  }); break;
            case "Gemini": services.UseGemini(o => { o.ApiKey = valid ? "offline" : " ";  }); break;
            case "OpenRouter": services.UseOpenRouter(o => { o.ApiKey = valid ? "offline" : " ";  }); break;
            case "Claude": services.UseClaude(o => { o.ApiKey = valid ? "offline" : " ";  }); break;
            default: throw new ArgumentException("Unknown provider.", nameof(name));
        }
    }

    private static void ResolveOptions(IServiceProvider provider, string name)
    {
        switch (name)
        {
            case "OpenAI": _ = provider.GetRequiredService<IOptions<OpenAIOptions>>().Value; break;
            case "AzureOpenAI": _ = provider.GetRequiredService<IOptions<AzureOpenAIOptions>>().Value; break;
            case "Groq": _ = provider.GetRequiredService<IOptions<GroqOptions>>().Value; break;
            case "Ollama": _ = provider.GetRequiredService<IOptions<OllamaOptions>>().Value; break;
            case "Gemini": _ = provider.GetRequiredService<IOptions<GeminiOptions>>().Value; break;
            case "OpenRouter": _ = provider.GetRequiredService<IOptions<OpenRouterOptions>>().Value; break;
            case "Claude": _ = provider.GetRequiredService<IOptions<ClaudeOptions>>().Value; break;
            default: throw new ArgumentException("Unknown provider.", nameof(name));
        }
    }
}
