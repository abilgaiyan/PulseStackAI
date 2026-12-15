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
    options.AddModel("research", model => model.Id = "openai/gpt-4.1");
    options.AddModel("classification", model => model.Id = "openai/gpt-4.1-mini");
});

using var provider = services.BuildServiceProvider();
var catalog = provider.GetRequiredService<INamedModelCatalog>();
var factory = provider.GetRequiredService<ModelAssetFactory>();
var model = factory.CreateNamed(modelAssetId, "research", catalog);
```

Supply your own API key and stable AssetId (modelAssetId). Use the resulting model's exact asset reference in an agent definition as with direct model creation.

Names are application-wide, case-insensitive and unique. Duplicate names fail when the named catalog is resolved. Different names can target the same provider model. Registration is local configuration, not a remote availability check. Azure OpenAI uses a deployment identifier. Existing default model and credential requirements remain unchanged.

Named models are included in the provider model catalog alongside existing configured availability. Names resolve at authoring time; persisted model assets retain the concrete provider/model pair, not the alias. Changing an alias does not rewrite existing assets. The existing URN convention is unchanged, so aliases for the same provider/model do not establish independent durable configuration identities.

Model-specific generation settings and pricing policies are not part of this contract. Existing pricing configuration remains unchanged. In particular, OpenRouter pricing refresh eligibility is not expanded by named registrations alone. The fluent agent name-selection facade is future work.
