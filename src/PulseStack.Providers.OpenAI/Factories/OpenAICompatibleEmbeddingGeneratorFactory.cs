using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.Factories;

/// <summary>Creates embedding generators for one named OpenAI-compatible endpoint.</summary>
public sealed class OpenAICompatibleEmbeddingGeneratorFactory : IEmbeddingGeneratorFactory
{
    // The OpenAI SDK requires a non-empty credential; local servers ignore it.
    private const string PlaceholderApiKey = "not-needed";

    private readonly string _providerName;
    private readonly IOptionsMonitor<OpenAICompatibleOptions> _options;

    public OpenAICompatibleEmbeddingGeneratorFactory(
        string providerName,
        IOptionsMonitor<OpenAICompatibleOptions> options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);

        _providerName = providerName;
        _options = options;
    }

    public IEmbeddingGenerator<string, Embedding<float>> Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        var options = _options.Get(_providerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Endpoint);

        return new OpenAIClient(
                new System.ClientModel.ApiKeyCredential(
                    string.IsNullOrWhiteSpace(options.ApiKey) ? PlaceholderApiKey : options.ApiKey),
                new OpenAIClientOptions { Endpoint = new Uri(options.Endpoint) })
            .GetEmbeddingClient(model)
            .AsIEmbeddingGenerator();
    }
}
