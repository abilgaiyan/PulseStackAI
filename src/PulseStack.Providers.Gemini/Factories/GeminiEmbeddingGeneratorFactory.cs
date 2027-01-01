using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.Gemini.Options;

namespace PulseStack.Providers.Gemini.Factories;

/// <summary>Creates embedding generators for Gemini, using the same API key as the chat client.</summary>
public sealed class GeminiEmbeddingGeneratorFactory : IEmbeddingGeneratorFactory
{
    private readonly GeminiOptions _options;

    public GeminiEmbeddingGeneratorFactory(IOptions<GeminiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
    }

    public IEmbeddingGenerator<string, Embedding<float>> Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ApiKey);

        return new Client(apiKey: _options.ApiKey).AsIEmbeddingGenerator(model);
    }
}
