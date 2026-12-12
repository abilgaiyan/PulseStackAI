using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class CostAggregationTests
{
    [Fact]
    public void No_known_cost_returns_unknown()
    {
        Assert.Null(CostAggregator.Aggregate([]));
        Assert.Null(CostAggregator.Aggregate([null, null]));
    }

    [Fact]
    public void Explicit_zero_is_known()
    {
        var zero = new AICost();
        Assert.Same(zero, CostAggregator.Aggregate([zero]));
        Assert.Equal(0m, zero.TotalCost);
        Assert.False(zero.IsPartial);
    }

    [Fact]
    public void Compatible_costs_are_added()
    {
        var result = CostAggregator.Aggregate([
            new AICost { PromptCost = 1m, CompletionCost = 2m },
            new AICost { PromptCost = 3m, CompletionCost = 4m, Currency = "usd" }
        ]);

        Assert.NotNull(result);
        Assert.Equal(4m, result.PromptCost);
        Assert.Equal(6m, result.CompletionCost);
        Assert.Equal(10m, result.TotalCost);
        Assert.Equal("USD", result.Currency);
        Assert.False(result.IsPartial);
    }

    [Fact]
    public void Missing_cost_marks_estimate_partial()
    {
        var result = CostAggregator.Aggregate([
            new AICost { PromptCost = 2m }, null
        ]);

        Assert.NotNull(result);
        Assert.Equal(2m, result.TotalCost);
        Assert.True(result.IsPartial);
    }

    [Fact]
    public void Nested_partial_status_is_preserved()
    {
        var result = CostAggregator.Aggregate([
            new AICost { PromptCost = 2m, IsPartial = true },
            new AICost { CompletionCost = 1m }
        ]);

        Assert.NotNull(result);
        Assert.Equal(3m, result.TotalCost);
        Assert.True(result.IsPartial);
    }

    [Fact]
    public void Incompatible_currencies_are_not_combined()
    {
        Assert.Null(CostAggregator.Aggregate([
            new AICost { Currency = "USD", PromptCost = 1m },
            new AICost { Currency = "EUR", PromptCost = 1m }
        ]));
        Assert.Null(CostAggregator.Aggregate([
            new AICost { Currency = "" }
        ]));
    }

    [Fact]
    public void Calculator_preserves_partial_usage()
    {
        var result = new CostCalculator().Calculate(
            new AIUsage { PromptTokens = 1000, IsPartial = true },
            new ModelPricing { InputPricePerMillionTokens = 2m });

        Assert.Equal(0.002m, result.TotalCost);
        Assert.True(result.IsPartial);
    }
}
