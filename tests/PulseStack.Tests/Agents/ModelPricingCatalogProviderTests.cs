using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ModelPricingCatalogProviderTests
{
    [Fact]
    public void Same_model_can_have_different_provider_prices()
    {
        var first = new ModelPricing
        {
            Provider = "first", Model = "model", InputPricePerMillionTokens = 1m
        };
        var second = new ModelPricing
        {
            Provider = "second", Model = "model", InputPricePerMillionTokens = 2m
        };
        var provider = new ModelPricingCatalogProvider(new Catalog([first, second]));
        Assert.True(provider.TryGetPricing("FIRST", "MODEL", out var a));
        Assert.True(provider.TryGetPricing("second", "model", out var b));
        Assert.Same(first, a);
        Assert.Same(second, b);
        Assert.False(provider.TryGetPricing("unknown", "model", out _));
    }

    [Fact]
    public void Explicit_free_pricing_is_accepted()
    {
        var pricing = new ModelPricing { Provider = "local", Model = "model" };
        var provider = new ModelPricingCatalogProvider(new Catalog([pricing]));
        Assert.True(provider.TryGetPricing("local", "model", out var result));
        Assert.Same(pricing, result);
    }

    [Theory]
    [InlineData("", "model")]
    [InlineData("provider", "")]
    public void Missing_identity_is_rejected(string provider, string model)
    {
        var resolver = new ModelPricingCatalogProvider(new Catalog([]));
        Assert.False(resolver.TryGetPricing(provider, model, out _));
    }

    [Theory]
    [InlineData("other", "model", 1, 1, "USD")]
    [InlineData("provider", "other", 1, 1, "USD")]
    [InlineData("provider", "model", -1, 1, "USD")]
    [InlineData("provider", "model", 1, -1, "USD")]
    [InlineData("provider", "model", 1, 1, "")]
    public void Invalid_catalog_result_is_rejected(
        string provider, string model, int input, int output, string currency)
    {
        var pricing = new ModelPricing
        {
            Provider = provider, Model = model,
            InputPricePerMillionTokens = input,
            OutputPricePerMillionTokens = output, Currency = currency
        };
        var resolver = new ModelPricingCatalogProvider(new FixedCatalog(pricing));
        Assert.False(resolver.TryGetPricing("provider", "model", out _));
    }

    private sealed class Catalog(IReadOnlyList<ModelPricing> entries) : IModelPricingCatalog
    {
        public ModelPricing? GetPricing(string provider, string model) =>
            entries.FirstOrDefault(entry =>
                string.Equals(entry.Provider, provider, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Model, model, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FixedCatalog(ModelPricing pricing) : IModelPricingCatalog
    {
        public ModelPricing? GetPricing(string provider, string model) => pricing;
    }
}
