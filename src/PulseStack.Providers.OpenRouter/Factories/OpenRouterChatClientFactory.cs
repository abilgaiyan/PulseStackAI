using System.Text.Json;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Models;
using Microsoft.Extensions.Options;
using OpenAI;
using PulseStack.Abstractions.Chat;
using PulseStack.Providers.OpenRouter.Options;

namespace PulseStack.Providers.OpenRouter.Factories;

public sealed class OpenRouterChatClientFactory
    : IConfiguredChatClientFactory
{
    private readonly OpenRouterOptions _options;
    private readonly System.ClientModel.Primitives.PipelineTransport? _transport;

    public OpenRouterChatClientFactory(
        IOptions<OpenRouterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    internal OpenRouterChatClientFactory(IOptions<OpenRouterOptions> options,
        System.ClientModel.Primitives.PipelineTransport transport) : this(options)
    {
        _transport = transport;
    }

    public IChatClient Create(string model, ProviderModelConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!string.Equals(configuration.Provider, "OpenRouter", StringComparison.Ordinal)
            || configuration.Version != 1)
            throw new NotSupportedException("Unsupported OpenRouter model configuration owner or version.");

        using var document = JsonDocument.Parse(configuration.Payload);
        var properties = document.RootElement.EnumerateObject();
        if (!properties.MoveNext())
            throw new ArgumentException("OpenRouter routing configuration is empty.", nameof(configuration));
        var property = properties.Current;
        if (!property.NameEquals("allowFallbacks")
            || property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || properties.MoveNext())
            throw new ArgumentException("Unsupported OpenRouter routing configuration.", nameof(configuration));

        return new OpenRouterRoutingChatClient(Create(model), property.Value.GetBoolean());
    }

    public IChatClient Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.Endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ApiKey);

        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(_options.Endpoint)
        };

        if (_transport is not null)
            clientOptions.Transport = _transport;

        var client = new OpenAIClient(
            new System.ClientModel.ApiKeyCredential(
                _options.ApiKey),
            clientOptions);

        return client
            .GetChatClient(model)
            .AsIChatClient();
    }
}