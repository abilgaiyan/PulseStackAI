using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.AzureOpenAI.Options;

namespace PulseStack.Providers.AzureOpenAI.Factories;

/// <summary>
/// Creates embedding generators for Azure OpenAI. The "model" is the name of an embedding deployment in
/// your Azure resource, the same way chat uses a chat deployment.
/// </summary>
public sealed class AzureOpenAIEmbeddingGeneratorFactory : IEmbeddingGeneratorFactory
{
    private readonly AzureOpenAIOptions _options;

    public AzureOpenAIEmbeddingGeneratorFactory(IOptions<AzureOpenAIOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
    }

    public IEmbeddingGenerator<string, Embedding<float>> Create(string deployment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deployment);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.Endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ApiKey);

        return new AzureOpenAIClient(new Uri(_options.Endpoint), new AzureKeyCredential(_options.ApiKey))
            .GetEmbeddingClient(deployment)
            .AsIEmbeddingGenerator();
    }
}
