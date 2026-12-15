using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Providers.OpenRouter.Options;

namespace PulseStack.Providers.OpenRouter.Models;

internal sealed class OpenRouterModelPricingPolicy(IOptions<OpenRouterOptions> options)
    : IModelPricingPolicy
{
    public ModelPricingOptions? GetOptions(string provider, string model)
    {
        if (!string.Equals(provider, "OpenRouter", StringComparison.OrdinalIgnoreCase))
            return null;

        var configured = options.Value;
        return string.Equals(model, configured.Model, StringComparison.OrdinalIgnoreCase)
            ? configured.Pricing : null;
    }
}
