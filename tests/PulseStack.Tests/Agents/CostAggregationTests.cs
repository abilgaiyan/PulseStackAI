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
        var conflict = Assert.IsType<AICost>(CostAggregator.Aggregate([
            new AICost { Currency = "USD", PromptCost = 1m },
            new AICost { Currency = "EUR", PromptCost = 1m }
        ]));
        Assert.True(conflict.HasCurrencyConflict);
        Assert.Null(conflict.MonetaryTotal);
        Assert.Null(conflict.TotalCost);
        var invalid = Assert.IsType<AICost>(CostAggregator.Aggregate([
            new AICost { Currency = "" }
        ]));
        Assert.True(invalid.HasCurrencyConflict);
        Assert.Null(invalid.MonetaryTotal);
    }

    [Fact]
    public void Currency_conflict_serializes_without_throwing()
    {
        var conflict = CostAggregator.Aggregate([
            new AICost { Currency = "USD", PromptCost = 1m },
            new AICost { Currency = "EUR", PromptCost = 2m }
        ]);
        using var document = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(conflict));
        Assert.True(document.RootElement.GetProperty("HasCurrencyConflict").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,
            document.RootElement.GetProperty("TotalCost").ValueKind);
    }

    [Fact]
    public void Nested_currency_conflict_cannot_become_a_partial_single_currency_total()
    {
        var child = CostAggregator.Aggregate([
            new AICost { Currency = "USD", PromptCost = 1m },
            new AICost { Currency = "EUR", PromptCost = 2m }
        ]);
        var parent = Assert.IsType<AICost>(CostAggregator.Aggregate([
            child, null, new AICost { Currency = "USD", PromptCost = 3m }
        ]));
        Assert.True(parent.HasCurrencyConflict);
        Assert.Null(parent.MonetaryTotal);
        Assert.True(parent.IsPartial);
    }

    [Fact]
    public void Reported_total_takes_precedence_over_breakdown()
    {
        var cost = new AICost
        {
            PromptCost = 1m, CompletionCost = 2m,
            ReportedTotalCost = 4m,
            Source = AICostSource.ProviderReported
        };
        Assert.Equal(4m, cost.TotalCost);
    }

    [Fact]
    public void Mixed_sources_preserve_effective_totals()
    {
        var result = CostAggregator.Aggregate([
            new AICost { PromptCost = 2m, Source = AICostSource.Estimated },
            new AICost { ReportedTotalCost = 5m, Source = AICostSource.ProviderReported }
        ]);
        Assert.NotNull(result);
        Assert.Equal(7m, result.TotalCost);
        Assert.Equal(AICostSource.Mixed, result.Source);
        Assert.False(result.IsPartial);
    }

    [Fact]
    public void Common_source_survives_partial_aggregation()
    {
        var result = CostAggregator.Aggregate([
            new AICost { ReportedTotalCost = 0m, Source = AICostSource.ProviderReported },
            new AICost { ReportedTotalCost = 2m, Source = AICostSource.ProviderReported },
            null
        ]);
        Assert.NotNull(result);
        Assert.Equal(2m, result.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, result.Source);
        Assert.True(result.IsPartial);
    }

    [Fact]
    public void Calculator_preserves_partial_usage()
    {
        var result = new CostCalculator().Calculate(
            new AIUsage { PromptTokens = 1000, IsPartial = true },
            new ModelPricing { InputPricePerMillionTokens = 2m });

        Assert.Equal(0.002m, result.TotalCost);
        Assert.Equal(AICostSource.Estimated, result.Source);
        Assert.True(result.IsPartial);
    }
}
