using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Agents.Applications;

namespace PulseStack.Knowledge;

/// <summary>Adds searchable documents to an application declared with <c>AddPulseStackApp</c>.</summary>
public static class PulseStackKnowledgeExtensions
{
    /// <summary>
    /// Declares a knowledge source named <paramref name="name"/>: documents that are split into passages,
    /// embedded and searched. Give it to an agent with <c>agent.Knowledge(name)</c>.
    /// </summary>
    /// <remarks>
    /// Embeddings come from an <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> of
    /// <c>string</c> and <c>Embedding&lt;float&gt;</c> registered in the service collection. The documents are
    /// loaded and embedded the first time an agent needs them and are kept in memory, so they are embedded
    /// again after each restart.
    /// </remarks>
    /// <example>
    /// <code>
    /// services.AddSingleton&lt;IEmbeddingGenerator&lt;string, Embedding&lt;float&gt;&gt;&gt;(embeddingGenerator);
    /// services.AddPulseStackApp("Support", app => app
    ///     .Knowledge("faq", k => k.FromFiles("docs/faq").TopK(4))
    ///     .Agent("Support", agent => agent.Model("default").Instructions("Answer from the reference material.").Knowledge("faq"))
    ///     .Run("Support"));
    /// </code>
    /// </example>
    public static PulseStackAppBuilder Knowledge(
        this PulseStackAppBuilder app,
        string name,
        Action<PulseStackKnowledgeBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new PulseStackKnowledgeBuilder(name);
        configure(builder);

        if (builder.Loaders.Count == 0)
            throw new InvalidOperationException($"Knowledge '{name}' declares no documents. Add some with FromFiles(...) or FromText(...).");

        return app.KnowledgeSource(name, provider =>
        {
            // Reported here, not from inside a step, because a step failure never shows its cause.
            foreach (var directory in builder.Directories.Where(d => !Directory.Exists(d)))
                throw new DirectoryNotFoundException($"Knowledge '{name}' reads files from '{directory}', which does not exist.");

            var embeddings = ResolveEmbeddings(name, builder, provider);

            StoreBackedKnowledgeIndex? stored = null;
            if (builder.StoreFactory is { } createStore)
            {
                var storedIndex = new StoreBackedKnowledgeIndex(createStore(provider));
                stored = storedIndex;

                // Loaded here, once, so a changed embedding model is reported with its message rather than
                // as a failed step. Task.Run keeps it independent of any synchronization context.
                var model = EmbeddingModelName(builder, embeddings);
                Task.Run(() => storedIndex.InitializeAsync(model, builder.RebuildOnModelChange)).GetAwaiter().GetResult();
            }

            return new IngestingKnowledgeSource(
                name,
                embeddings,
                builder.Loaders,
                new VectorKnowledgeSourceOptions
                {
                    TopK = builder.ResultCount,
                    MinScore = builder.Score,
                    MaxBytes = builder.Bytes
                },
                new ChunkingOptions { MaxChunkCharacters = builder.ChunkCharacters },
                stored);
        });
    }

    private static IEmbeddingGenerator<string, Embedding<float>> ResolveEmbeddings(
        string name,
        PulseStackKnowledgeBuilder builder,
        IServiceProvider services)
    {
        if (builder.EmbeddingProvider is { } providerName)
        {
            var registrations = services.GetServices<EmbeddingGeneratorFactoryRegistration>().ToArray();
            var registration = registrations.FirstOrDefault(r =>
                string.Equals(r.Provider, providerName, StringComparison.OrdinalIgnoreCase));

            if (registration is null)
            {
                throw new InvalidOperationException(
                    $"Knowledge '{name}' embeds with provider '{providerName}', which has no embedding support registered. " +
                    $"Providers with embeddings: {(registrations.Length == 0 ? "none" : string.Join(", ", registrations.Select(r => r.Provider)))}. " +
                    "Register the provider, for example with UseOpenAI or UseOllama.");
            }

            return registration.Factory.Create(builder.EmbeddingModel!);
        }

        return services.GetService<IEmbeddingGenerator<string, Embedding<float>>>()
            ?? throw new InvalidOperationException(
                $"Knowledge '{name}' needs an embedding generator. Call Embeddings(provider, model) on it, or register an " +
                "IEmbeddingGenerator<string, Embedding<float>> in the service collection.");
    }

    // Identifies the model the vectors come from, so a store made with another model is noticed.
    private static string EmbeddingModelName(
        PulseStackKnowledgeBuilder builder,
        IEmbeddingGenerator<string, Embedding<float>> embeddings)
    {
        if (builder.EmbeddingProvider is { } provider)
            return $"{provider.ToLowerInvariant()}/{builder.EmbeddingModel}";

        var metadata = embeddings.GetService<EmbeddingGeneratorMetadata>();
        return metadata?.DefaultModelId is { Length: > 0 } model
            ? $"{metadata.ProviderName ?? "embeddings"}/{model}".ToLowerInvariant()
            : "unknown";
    }
}
