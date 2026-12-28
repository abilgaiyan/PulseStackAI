using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.Factories;

/// <summary>Creates embedding generators for OpenAI, using the same API key as the chat client.</summary>
public sealed class OpenAIEmbeddingGeneratorFactory : IEmbeddingGeneratorFactory
{
    private readonly OpenAIOptions _options;

    public OpenAIEmbeddingGeneratorFactory(IOptions<OpenAIOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
    }

    public IEmbeddingGenerator<string, Embedding<float>> Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ApiKey);

        return new OpenAIClient(_options.ApiKey)
            .GetEmbeddingClient(model)
            .AsIEmbeddingGenerator();
    }
}
