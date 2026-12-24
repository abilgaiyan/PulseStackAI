# Named model registration

Register reusable model names through any built-in provider's typed options.

```csharp
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenRouter.DependencyInjection;

var services = new ServiceCollection();
services.AddPulseStack();
services.UseOpenRouter(options =>
{
    options.ApiKey = apiKey;
    options.AddModel("research", model =>
    {
        model.Id = "openai/gpt-4.1";
        model.Temperature = 0.3f;
        model.MaxOutputTokens = 4096;
    });
    options.AddModel("classification", model => model.Id = "openai/gpt-4.1-mini");
});

using var provider = services.BuildServiceProvider();
var catalog = provider.GetRequiredService<INamedModelCatalog>();
var factory = provider.GetRequiredService<ModelAssetFactory>();
var model = factory.CreateNamedConfiguration(modelAssetId, "research", catalog);
```

Supply your own API key and stable AssetId (modelAssetId). Use the resulting model's exact asset reference in an agent definition as with direct model creation.

Names are application-wide, case-insensitive and unique. Duplicate names fail when the named catalog is resolved. Different names can target the same provider model. Registration is local configuration, not a remote availability check. Azure OpenAI uses a deployment identifier. Existing default model and credential requirements remain unchanged.

Named models are included in the provider model catalog alongside existing configured availability. Names resolve at authoring time; persisted model assets retain the concrete provider/model pair, not the alias. Changing an alias does not rewrite existing assets. Persisted assets also retain their immutable execution settings. Use a different stable AssetId for each independent configuration. CreateNamedConfiguration always derives its URN from that ID, even when all settings are unspecified. Use this method consistently when editing a configuration. The existing CreateNamed and Create methods preserve legacy provider/model URNs for unspecified settings and use configuration URNs for configured settings; switching between these modes changes the URN. Do not use that transition as an in-place version update.

Temperature and MaxOutputTokens are optional. Temperature must be finite and nonnegative; token limits must be positive integers. Provider-specific limits and support remain the provider's responsibility. The composed agent passes these settings to Microsoft.Extensions.AI ChatOptions; an existing explicit binding temperature takes precedence. Unspecified settings leave provider defaults intact. Output token limits apply per provider request, not to an entire workflow.

Settings are stored in the optional settings member of the schema 1.0 model document. Updated readers accept existing documents unchanged; older strict readers reject documents containing this member. Upgrade readers before publishing configured documents. Creating an asset still produces its initial version; use the existing persistence/version lifecycle rather than overwriting published content.

Named model pricing policies are not part of this contract. Existing pricing configuration remains unchanged. In particular, OpenRouter pricing refresh eligibility is not expanded by named registrations alone. The fluent agent name-selection facade is future work.


## Provider-specific model configuration

OpenRouter supports typed routing configuration through `AddConfiguredModel`:

```csharp
options.AddConfiguredModel("research", model =>
{
    model.Id = "openai/gpt-4.1";
    model.Temperature = 0.3f;
    model.MaxOutputTokens = 4096;
    model.Routing.AllowFallbacks = false;
});
```

`AllowFallbacks` is optional: true and false are transmitted as
`provider.allow_fallbacks`; null omits the routing property. Existing
`AddModel` registrations remain supported. Use `CreateNamedConfiguration`
with a stable asset ID when authoring a configuration that may evolve.

The registration snapshots provider-specific settings into an immutable
provider-owned configuration envelope. The optional `providerConfiguration`
member of the schema 1.0 model document stores its provider, positive format
version and opaque JSON payload. Credentials remain in execution environment
configuration, not in the routing payload. Updated readers accept legacy
documents; older strict readers reject the new optional member.

Restored assets do not require the original named registration. The execution
environment must still register the provider and supply credentials. The
realizer rejects configuration for a factory that does not support the
configured-client contract. OpenRouter rejects unsupported envelope versions,
owners and routing payloads rather than silently dropping settings.

Routing is applied independently to ordinary and streaming SDK requests,
including repeated ordinary agent tool iterations. Common execution settings
and existing usage and cost accounting remain supported. Configured OpenRouter
clients reject caller-supplied `ChatOptions.RawRepresentationFactory` to
avoid mutating caller-owned native SDK options. Unconfigured clients retain
their existing behavior.

Provider-specific settings are not portable across providers. Other built-in
providers continue to support the existing common settings contract; this
feature does not introduce their provider-specific options.

## OpenAI-compatible endpoints

Any service that speaks the OpenAI chat completions protocol (LM Studio, vLLM, LocalAI,
Together, a corporate gateway) can be registered without writing a provider package:

```csharp
services.UseOpenAICompatible("LMStudio", o =>
{
    o.Endpoint = "http://localhost:1234/v1";
    o.Model = "qwen2.5-7b-instruct";      // default model
    o.ApiKey = "optional";                 // omit for servers that do not need one
    o.AddModel("fast", m => { m.Id = "qwen2.5-3b-instruct"; m.Temperature = 0.2f; });
});
```

The first argument is the provider id used in model assets and named models. Call the method
once per endpoint; provider names must be unique. The first provider registered also supplies
the default `IChatClient`, like the built-in providers.
