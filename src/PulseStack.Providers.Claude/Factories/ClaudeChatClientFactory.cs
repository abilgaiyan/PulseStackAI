using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Providers.Claude.Options;

namespace PulseStack.Providers.Claude.Factories;

public sealed class ClaudeChatClientFactory : IChatClientFactory
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ClaudeOptions _options;

    public ClaudeChatClientFactory(
        IServiceProvider serviceProvider,
        IOptions<ClaudeOptions> options)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(options);

        _serviceProvider = serviceProvider;
        _options = options.Value;
    }

    public IChatClient Create(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.ApiKey);

        var client = string.IsNullOrWhiteSpace(_options.BaseUrl)
            ? new AnthropicClient { ApiKey = _options.ApiKey }
            : new AnthropicClient { ApiKey = _options.ApiKey, BaseUrl = _options.BaseUrl };

        var builder = client.AsIChatClient(model).AsBuilder();

        if (_options.UseOpenTelemetry)
        {
            builder.UseOpenTelemetry();
        }

        if (_options.UseLogging)
        {
            builder.UseLogging();
        }

        return builder.Build(_serviceProvider);
    }
}
