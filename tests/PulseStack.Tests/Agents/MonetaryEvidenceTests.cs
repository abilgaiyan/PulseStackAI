using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class MonetaryEvidenceTests
{
    [Theory]
    [InlineData("provider")]
    [InlineData("model")]
    [InlineData("input")]
    [InlineData("output")]
    [InlineData("currency")]
    public void Invalid_plugin_pricing_is_not_estimated(string invalid)
    {
        var pricing = new ModelPricing
        {
            Provider = invalid == "provider" ? "other" : "provider",
            Model = invalid == "model" ? "other" : "model",
            InputPricePerMillionTokens = invalid == "input" ? -1m : 1m,
            OutputPricePerMillionTokens = invalid == "output" ? -1m : 1m,
            Currency = invalid == "currency" ? "" : "USD"
        };
        Assert.Null(new ExecutionCostResolver(new PricingProvider(pricing), new CostCalculator())
            .Resolve(Usage()));
    }

    [Theory]
    [InlineData(-1L, 2L, 1L)]
    [InlineData(5L, -1L, 4L)]
    [InlineData(5L, 2L, -1L)]
    [InlineData(5L, 2L, 6L)]
    public void Invalid_usage_is_not_estimated(long prompt, long completion, long total)
    {
        Assert.Null(Resolver().Resolve(new AIUsage
        {
            Provider = "provider", Model = "model",
            PromptTokens = prompt, CompletionTokens = completion, ReportedTotalTokens = total
        }));
    }

    [Theory]
    [InlineData("total")]
    [InlineData("component")]
    [InlineData("currency")]
    [InlineData("conflict")]
    public void Invalid_reported_cost_falls_back_to_estimation(string invalid)
    {
        var reported = new AICost
        {
            Source = AICostSource.ProviderReported,
            ReportedTotalCost = invalid == "total" ? -1m : 1m,
            PromptCost = invalid == "component" ? -1m : 0m,
            Currency = invalid == "currency" ? "" : "USD",
            HasCurrencyConflict = invalid == "conflict"
        };
        var cost = Assert.IsType<AICost>(Resolver().Resolve(Usage(), reported));
        Assert.Equal(AICostSource.Estimated, cost.Source);
        Assert.Equal(0.000007m, cost.TotalCost);
    }

    [Fact]
    public void Invalid_calculator_result_is_rejected()
    {
        Assert.Null(new ExecutionCostResolver(new PricingProvider(ValidPricing()), new InvalidCalculator())
            .Resolve(Usage()));
    }

    private static AIUsage Usage() => new()
    {
        Provider = "provider", Model = "model", PromptTokens = 5, CompletionTokens = 2
    };

    private static ModelPricing ValidPricing() => new()
    {
        Provider = "provider", Model = "model",
        InputPricePerMillionTokens = 1m, OutputPricePerMillionTokens = 1m
    };

    private static ExecutionCostResolver Resolver() =>
        new(new PricingProvider(ValidPricing()), new CostCalculator());

    private sealed class PricingProvider(ModelPricing value) : IModelPricingProvider
    {
        public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
        {
            pricing = value;
            return true;
        }
    }

    private sealed class InvalidCalculator : ICostCalculator
    {
        public AICost Calculate(AIUsage usage, ModelPricing pricing) => new() { PromptCost = -1m };
    }
}
