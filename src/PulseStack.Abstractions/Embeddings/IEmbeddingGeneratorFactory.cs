using Microsoft.Extensions.AI;

namespace PulseStack.Abstractions.Embeddings;

/// <summary>Creates embedding generators for one provider, the way <c>IChatClientFactory</c> creates chat clients.</summary>
public interface IEmbeddingGeneratorFactory
{
    /// <summary>Creates a generator for the named embedding model, for example <c>text-embedding-3-small</c>.</summary>
    IEmbeddingGenerator<string, Embedding<float>> Create(string model);
}

/// <summary>Registers the embedding support of one provider, found by its provider name.</summary>
public sealed record EmbeddingGeneratorFactoryRegistration(
    string Provider,
    IEmbeddingGeneratorFactory Factory);
