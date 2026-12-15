using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class CostOverflowTests
{
    [Fact]
    public void Individual_total_overflow_is_unavailable()
    {
        var cost = new AICost { PromptCost = decimal.MaxValue, CompletionCost = 1m };
        Assert.Null(cost.TotalCost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Aggregate_overflow_survives_nested_aggregation(bool reported)
    {
        var first = reported
            ? new AICost { ReportedTotalCost = decimal.MaxValue, Source = AICostSource.ProviderReported }
            : new AICost { PromptCost = decimal.MaxValue, Source = AICostSource.Estimated };
        var second = new AICost { CompletionCost = 1m, Source = AICostSource.Estimated };
        var aggregate = Assert.IsType<AICost>(CostAggregator.Aggregate([first, second]));
        Assert.True(aggregate.HasArithmeticOverflow);
        Assert.True(aggregate.IsPartial);
        Assert.False(aggregate.HasCurrencyConflict);
        Assert.Null(aggregate.TotalCost);
        Assert.Equal("USD", aggregate.Currency);

        var nested = Assert.IsType<AICost>(CostAggregator.Aggregate([aggregate, second]));
        Assert.True(nested.HasArithmeticOverflow);
        Assert.Null(nested.TotalCost);
    }

    [Fact]
    public void Component_sum_overflow_is_unavailable()
    {
        var first = new AICost { PromptCost = decimal.MaxValue };
        var second = new AICost { PromptCost = 1m };
        var result = Assert.IsType<AICost>(CostAggregator.Aggregate([first, second]));
        Assert.True(result.HasArithmeticOverflow);
        Assert.Null(result.TotalCost);
    }
}
