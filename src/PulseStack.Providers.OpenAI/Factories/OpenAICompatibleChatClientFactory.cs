using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using PulseStack.Abstractions.Chat;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.Factories;

/// <summary>Creates chat clients for one named OpenAI-compatible endpoint.</summary>
public sealed class OpenAICompatibleChatClientFactory : IChatClientFactory
{
    // The OpenAI SDK requires a non-empty credential; local servers ignore it.
    private const string PlaceholderApiKey = "not-needed";

    private readonly string _providerName;
    private readonly IOptionsMonitor<OpenAICompatibleOptions> _options;

    public OpenAICompatibleChatClientFactory(
        string providerName,
        IOptionsMonitor<OpenAICompatibleOptions> options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);

        _providerName = providerName;
        _options = options;
    }

    public IChatClient Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        var options = _options.Get(_providerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Endpoint);

        var client = new OpenAIClient(
            new System.ClientModel.ApiKeyCredential(
                string.IsNullOrWhiteSpace(options.ApiKey) ? PlaceholderApiKey : options.ApiKey),
            new OpenAIClientOptions { Endpoint = new Uri(options.Endpoint) });

        return client
            .GetChatClient(model)
            .AsIChatClient();
    }
}
