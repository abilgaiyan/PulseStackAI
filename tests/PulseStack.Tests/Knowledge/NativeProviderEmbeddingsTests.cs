using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.AzureOpenAI.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.Factories;
using PulseStack.Providers.Gemini.DependencyInjection;
using PulseStack.Providers.Gemini.Factories;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class NativeProviderEmbeddingsTests
{
    [Fact]
    public void Gemini_registers_embedding_support_under_its_provider_name()
    {
        var services = new ServiceCollection();
        services.UseGemini("test-api-key");
        services.UseGemini("test-api-key");
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(provider.GetServices<EmbeddingGeneratorFactoryRegistration>());

        Assert.Equal("Gemini", registration.Provider);
        Assert.IsType<GeminiEmbeddingGeneratorFactory>(registration.Factory);
        Assert.IsAssignableFrom<IEmbeddingGenerator<string, Embedding<float>>>(registration.Factory.Create("gemini-embedding-001"));
    }

    [Fact]
    public void Azure_OpenAI_registers_embedding_support_and_treats_the_model_as_a_deployment()
    {
        var services = new ServiceCollection();
        services.UseAzureOpenAI(options =>
        {
            options.ApiKey = "test-api-key";
            options.Endpoint = "https://example.openai.azure.com";
            options.Deployment = "chat";
        });
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(provider.GetServices<EmbeddingGeneratorFactoryRegistration>());

        Assert.Equal("AzureOpenAI", registration.Provider);
        Assert.IsType<AzureOpenAIEmbeddingGeneratorFactory>(registration.Factory);
        Assert.IsAssignableFrom<IEmbeddingGenerator<string, Embedding<float>>>(registration.Factory.Create("embed-deployment"));
    }

    [Fact]
    public void A_blank_model_is_rejected()
    {
        var services = new ServiceCollection();
        services.UseGemini("test-api-key");
        using var provider = services.BuildServiceProvider();
        var registration = Assert.Single(provider.GetServices<EmbeddingGeneratorFactoryRegistration>());

        Assert.ThrowsAny<ArgumentException>(() => registration.Factory.Create(" "));
    }
}
