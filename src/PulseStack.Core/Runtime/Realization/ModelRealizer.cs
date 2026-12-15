using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Providers;

namespace PulseStack.Core.Runtime.Realization;

public sealed class ModelRealizer
{
    private readonly IProviderResolver _providerResolver;

    public ModelRealizer(IProviderResolver providerResolver)
    {
        ArgumentNullException.ThrowIfNull(providerResolver);
        _providerResolver = providerResolver;
    }

    public IChatClient Realize(ModelAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        asset.Id.EnsureValid();
        ArgumentException.ThrowIfNullOrWhiteSpace(asset.Options.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(asset.Options.Model);

        var provider = _providerResolver.Resolve(asset.Options.Provider);

        if (asset.Options.Configuration is not { } configuration)
            return provider.Create(asset.Options.Model);

        if (!string.Equals(asset.Options.Provider, configuration.Provider, StringComparison.Ordinal))
            throw new InvalidOperationException("Configuration owner must match the model provider.");

        if (provider is not IConfiguredChatClientFactory configuredFactory)
            throw new NotSupportedException($"Provider '{asset.Options.Provider}' does not support model configuration.");

        return configuredFactory.Create(asset.Options.Model, configuration);
    }
}
