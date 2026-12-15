# Execution accounting

PulseStackAI exposes execution duration, token usage and monetary cost through runtime results. Monetary cost is optional evidence, not an invoice or a spending limit.

## Configure OpenRouter pricing

```csharp
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenRouter.DependencyInjection;

var services = new ServiceCollection();
services.AddPulseStack();
services.AddPulseStackAgents();
services.UseOpenRouter(options =>
{
    options.ApiKey = apiKey; // Obtain from application secret configuration.
    options.Model = "openai/gpt-4.1-mini";
    options.Pricing.UseAutomatic();
});

using var provider = services.BuildServiceProvider();
await provider.RefreshModelPricingAsync();
```

This is the accounting-related portion of application composition; follow the [declarative application guide](declarative-application.md) for asset storage, workflow registration and invocation.

Automatic mode uses a valid external configured catalog entry before cached discovery rates. Refresh is explicit: registration and execution do not initiate pricing discovery. Without available rates or reported cost, cost is unknown.

For negotiated rates, replace the pricing configuration with:

```csharp
options.Pricing.UseConfigured(
    inputPricePerMillionTokens: 1.25m,
    outputPricePerMillionTokens: 5m,
    currency: "USD");
```

These numbers are illustrative, not current model prices. Rates are monetary units per million tokens; zero is valid.

To disable estimation for the selected model:

```csharp
options.Pricing.Disable();
```

Valid provider-reported cost takes precedence in every mode. Token accounting is unaffected. Configured mode uses explicit model rates rather than the catalog or cache. The policy applies to the selected OpenRouter model only; other models retain default resolution. Explicit custom IModelPricingProvider registrations remain authoritative. Configure options before building the service provider.

The existing UseOpenRouter(apiKey, model) overload remains supported. It does not automatically perform discovery.

## Refresh lifecycle

Call RefreshModelPricingAsync again when the application needs updated rates. Configured or disabled OpenRouter models do not require discovery unless other models are declared in AvailableModels. Other provider sources participate according to their refresh eligibility.

Refresh is sequential and fail-fast. A failed provider refresh preserves its previous snapshot; earlier successful provider refreshes are not rolled back. Cancellation propagates. Applications may handle refresh errors and continue with last-known-good rates, or require a successful refresh before execution. Snapshots are in memory and do not expire automatically. No background scheduler is installed.

## Interpret execution results

Agent and workflow results expose Cost; pipeline results expose TotalCost; application invocation results expose Cost. Inspect the nullable cost and its nullable TotalCost before displaying a monetary amount.

- ProviderReported: monetary evidence supplied by the provider response.
- Estimated: calculated using token counts and model rates.
- Mixed: aggregate containing different cost sources.
- IsPartial: some consumption or pricing dimensions are not fully represented.
- HasCurrencyConflict or HasArithmeticOverflow: no reliable aggregate monetary total.

Unknown cost is not zero. Do not sum different currencies or count both a parent aggregate and its children. Retry and tool-call consumption can contribute to aggregate cost. Interrupted executions may have incomplete evidence; these results are not a durable billing ledger.

OpenRouter discovery currently normalizes prompt and completion token rates and marks additional pricing dimensions conservatively as partial. Other providers can supply configured catalogs or custom pricing providers; automatic discovery and reported-cost extraction are not implemented for every provider.

See the Usage & Cost Intelligence scenario in PulseStack.Showcase for an offline illustration. The composed-agent SDK regression uses simulated HTTP responses, not live billing evidence.
