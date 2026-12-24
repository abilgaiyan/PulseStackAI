# Add a Provider Plugin

Provider integrations can live in their own NuGet packages, which reference
`PulseStack.Core`. Plugins are registered explicitly during application
composition; they are not discovered or loaded dynamically. A plugin supplies an
`IChatClientFactory` and an `IModelCatalogSource`, then registers both through
`AddPulseStackProvider` from `PulseStack.Core`.

```csharp
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Core.DependencyInjection;

public static class AcmeProviderExtensions
{
    public static IServiceCollection UseAcme(
        this IServiceCollection services,
        Action<AcmeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddPulseStackProvider(
            "Acme",
            provider => provider.GetRequiredService<AcmeChatClientFactory>(),
            provider => provider.GetRequiredService<AcmeModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<AcmeOptions>>().Value;
                return provider.GetRequiredService<AcmeChatClientFactory>().Create(options.Model);
            });

        services.AddOptions<AcmeOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Acme Model is required.");

        services.TryAddSingleton<AcmeChatClientFactory>();
        services.TryAddSingleton<AcmeModelCatalogSource>();
        return services;
    }
}
```

`AddPulseStackProvider` registers the provider's chat-client factory and model
catalog source, and optionally the default `IChatClient`. The factory and catalog
delegates are resolved from the application's service provider. Provider-specific
configuration, option validation, client creation, model listing, and any
provider-specific capabilities remain owned by the plugin.

Provider names are case-insensitively unique across integrations that use this
registration API. Use the same name in Model Assets and named-model registrations.
If the plugin should not provide the default `IChatClient`, omit the final
delegate; provider-backed application execution resolves clients through the
registered factory by provider name.

See the built-in provider packages for examples with provider-specific options,
named models, and additional services.
