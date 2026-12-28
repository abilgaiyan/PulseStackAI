using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Providers.Ollama.Options;

namespace PulseStack.Providers.Ollama.Factories;

/// <summary>Creates embedding generators for Ollama, for example with the <c>nomic-embed-text</c> model.</summary>
public sealed class OllamaEmbeddingGeneratorFactory : IEmbeddingGeneratorFactory
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaOptions _options;

    public OllamaEmbeddingGeneratorFactory(
        IHttpClientFactory httpClientFactory,
        IOptions<OllamaOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);

        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public IEmbeddingGenerator<string, Embedding<float>> Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.Endpoint);

        var httpClient = _httpClientFactory.CreateClient("PulseStack.Ollama");
        httpClient.BaseAddress = new Uri(_options.Endpoint);

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        return new OllamaApiClient(httpClient) { SelectedModel = model };
    }
}
