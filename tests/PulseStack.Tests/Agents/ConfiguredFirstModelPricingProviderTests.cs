using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ConfiguredFirstModelPricingProviderTests
{
    [Theory]
    [InlineData("configured", "0.000014")]
    [InlineData("free", "0")]
    [InlineData("missing", "0.000007")]
    [InlineData("invalid", "0.000007")]
    [InlineData("wrong-model", "0.000007")]
    [InlineData("no-catalog", "0.000007")]
    [InlineData("reported", "0.01")]
    [InlineData("reported-zero", "0")]
    [InlineData("throwing", null)]
    public void Execution_cost_respects_pricing_precedence(string scenario, string? expected)
    {
        var cache = new ModelPricingSnapshotCache();
        cache.ReplaceSnapshot("provider", [Price(1m)]);
        IModelPricingCatalog? configured = scenario == "no-catalog" ? null : new Catalog(scenario);
        var resolver = new ExecutionCostResolver(
            new ConfiguredFirstModelPricingProvider(cache, configured), new CostCalculator());
        var reported = scenario is "reported" or "reported-zero"
            ? new AICost
            {
                Source = AICostSource.ProviderReported,
                ReportedTotalCost = scenario == "reported" ? 0.01m : 0m
            }
            : null;
        var cost = resolver.Resolve(new AIUsage
        {
            Provider = "provider", Model = "model", PromptTokens = 5, CompletionTokens = 2
        }, reported);

        if (expected is null)
        {
            Assert.Null(cost);
            return;
        }

        var actual = Assert.IsType<AICost>(cost);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), actual.TotalCost);
        Assert.Equal(reported is null ? AICostSource.Estimated : AICostSource.ProviderReported, actual.Source);
        if (reported is not null)
            Assert.Same(reported, actual);
    }

    [Fact]
    public void Missing_rates_remain_unknown()
    {
        var provider = new ConfiguredFirstModelPricingProvider(new ModelPricingSnapshotCache());
        Assert.False(provider.TryGetPricing("provider", "model", out _));
    }

    private static ModelPricing Price(decimal rate, string model = "model") => new()
    {
        Provider = "provider", Model = model,
        InputPricePerMillionTokens = rate, OutputPricePerMillionTokens = rate
    };

    private sealed class Catalog(string scenario) : IModelPricingCatalog
    {
        public ModelPricing? GetPricing(string provider, string model) => scenario switch
        {
            "missing" => null,
            "free" => Price(0m),
            "invalid" => Price(-1m),
            "wrong-model" => Price(2m, "other"),
            "throwing" or "reported" or "reported-zero" => throw new InvalidOperationException("Unavailable"),
            _ => Price(2m)
        };
    }
}
