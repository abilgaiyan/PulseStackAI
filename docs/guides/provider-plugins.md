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

## Configuration binding and startup validation

Every built-in provider can be registered from a configuration section. Property names match the provider's options type:

```csharp
// appsettings.json: { "PulseStack": { "Groq": { "ApiKey": "...", "Model": "llama-3.3-70b-versatile" } } }
services.UseGroq(builder.Configuration.GetSection("PulseStack:Groq"));

services.UseOpenAICompatible("LMStudio", builder.Configuration.GetSection("PulseStack:LMStudio"));
```

Provider options are validated when the host starts (`ValidateOnStart`), so a missing API key or endpoint fails at startup instead of on the first model call. Applications that do not use the generic host can call `provider.GetRequiredService<IStartupValidator>().Validate()` themselves. Collection properties such as `AvailableModels` may not bind from configuration; set them in code.

## Claude (Anthropic)

`PulseStack.Providers.Claude` connects to the Claude API through Anthropic's official C# SDK:

```csharp
services.UseClaude(apiKey);                                   // default model: claude-sonnet-5-5
services.UseClaude(options => { options.ApiKey = key; options.Model = "claude-haiku-5-5"; });

services.AddPulseStackApp("support", app => app
    .Model("assistant", "Claude", "claude-sonnet-5-5")
    .Agent("Helper", a => a.Model("assistant").Instructions("Answer briefly."))
    .Run("Helper"));
```

The provider name is `Claude`. `BaseUrl` is optional and points the client at a gateway or proxy. The model id you name in `Model(...)` must be one the provider lists: its configured `Model`, its `AvailableModels`, or a named model added with `options.AddModel(...)`. The package is not part of the published package set yet.
