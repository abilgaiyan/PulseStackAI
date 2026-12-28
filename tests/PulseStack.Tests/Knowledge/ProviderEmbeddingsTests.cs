using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using PulseStack.Knowledge;
using PulseStack.Providers.Ollama.DependencyInjection;
using PulseStack.Providers.OpenAI.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class ProviderEmbeddingsTests
{
    private sealed class FakeFactory(HashingEmbeddingGenerator embedder) : IEmbeddingGeneratorFactory
    {
        public List<string> Models { get; } = [];

        public IEmbeddingGenerator<string, Embedding<float>> Create(string model)
        {
            Models.Add(model);
            return embedder;
        }
    }

    private static IPulseStackApp Build(IServiceCollection services)
    {
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["answer"]));
        services.AddPulseStackApp("Embeddings App", app => app
            .Knowledge("faq", k => k
                .FromText("refunds.md", "# Refunds\nA refund is paid back to the original card.")
                .Embeddings("Fake", "tiny-embed"))
            .Agent("Support", agent => agent.Model("Scripted", "offline").Instructions("Answer.").Knowledge("faq"))
            .Run("Support"));

        return services.BuildServiceProvider().GetRequiredService<IPulseStackApp>();
    }

    [Fact]
    public async Task The_named_provider_creates_the_embedding_generator_for_the_chosen_model()
    {
        var embedder = new HashingEmbeddingGenerator();
        var factory = new FakeFactory(embedder);
        var services = new ServiceCollection();
        services.AddSingleton(new EmbeddingGeneratorFactoryRegistration("fake", factory));

        var result = await Build(services).RunAsync("refund card");

        Assert.True(result.Success, result.Error);
        Assert.Equal(["tiny-embed"], factory.Models);
        Assert.True(embedder.TextsEmbedded > 0);
    }

    [Fact]
    public async Task A_provider_without_embedding_support_fails_and_names_the_ones_that_have_it()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EmbeddingGeneratorFactoryRegistration("Other", new FakeFactory(new HashingEmbeddingGenerator())));

        var app = Build(services);
        var exception = await Record.ExceptionAsync(() => app.RunAsync("refund"));
        var result = exception is null ? await app.RunAsync("refund") : null;

        var message = exception?.ToString() ?? result?.Error ?? string.Empty;
        Assert.Contains("Fake", message);
        Assert.Contains("Other", message);
    }

    [Fact]
    public void OpenAI_registers_embedding_support_that_creates_a_generator()
    {
        var services = new ServiceCollection();
        services.UseOpenAI("test-key");
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(
            provider.GetServices<EmbeddingGeneratorFactoryRegistration>(),
            r => r.Provider == "OpenAI");

        Assert.NotNull(registration.Factory.Create("text-embedding-3-small"));
    }

    [Fact]
    public void Ollama_registers_embedding_support_that_creates_a_generator()
    {
        var services = new ServiceCollection();
        services.UseOllama("http://localhost:11434", "llama3");
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(
            provider.GetServices<EmbeddingGeneratorFactoryRegistration>(),
            r => r.Provider == "Ollama");

        Assert.NotNull(registration.Factory.Create("nomic-embed-text"));
    }
}
