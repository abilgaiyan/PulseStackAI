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
