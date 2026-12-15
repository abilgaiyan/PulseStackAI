using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ModelPricingSnapshotCacheTests
{
    [Fact]
    public void Lookup_is_case_insensitive_and_provider_specific()
    {
        var cache = new ModelPricingSnapshotCache();
        var first = Price("one", "model", 0m);
        var second = Price("two", "model", 2m);
        cache.ReplaceSnapshot("one", [first]);
        cache.ReplaceSnapshot("two", [second]);
        Assert.Same(first, cache.GetPricing("ONE", "MODEL"));
        Assert.Same(second, cache.GetPricing("two", "model"));
        Assert.Null(cache.GetPricing("three", "model"));
        Assert.Null(cache.GetPricing("one", "missing"));
    }

    [Fact]
    public void Replacement_removes_old_models_without_affecting_other_providers()
    {
        var cache = new ModelPricingSnapshotCache();
        var other = Price("two", "model", 2m);
        cache.ReplaceSnapshot("one", [Price("one", "old", 1m)]);
        cache.ReplaceSnapshot("two", [other]);
        var replacement = Price("one", "new", 3m);
        cache.ReplaceSnapshot("ONE", [replacement]);
        Assert.Null(cache.GetPricing("one", "old"));
        Assert.Same(replacement, cache.GetPricing("one", "new"));
        cache.ReplaceSnapshot("one", []);
        Assert.Null(cache.GetPricing("one", "new"));
        Assert.Same(other, cache.GetPricing("two", "model"));
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("model")]
    [InlineData("currency")]
    [InlineData("negative")]
    [InlineData("duplicate")]
    public void Invalid_snapshot_preserves_previous_rates(string invalid)
    {
        var cache = new ModelPricingSnapshotCache();
        var previous = Price("one", "old", 1m);
        cache.ReplaceSnapshot("one", [previous]);
        var candidate = new ModelPricing
        {
            Provider = invalid == "provider" ? "two" : "one",
            Model = invalid == "model" ? "" : "NEW",
            Currency = invalid == "currency" ? "" : "USD",
            InputPricePerMillionTokens = invalid == "negative" ? -1m : 1m
        };
        Assert.Throws<ArgumentException>(() =>
            cache.ReplaceSnapshot("one", [Price("one", "new", 2m), candidate]));
        Assert.Same(previous, cache.GetPricing("one", "old"));
        Assert.Null(cache.GetPricing("one", "new"));
    }

    [Fact]
    public void Published_snapshot_does_not_depend_on_input_collection()
    {
        var cache = new ModelPricingSnapshotCache();
        var price = Price("one", "model", 1m);
        var input = new List<ModelPricing> { price };
        cache.ReplaceSnapshot("one", input);
        input.Clear();
        Assert.Same(price, cache.GetPricing("one", "model"));
    }

    [Fact]
    public void Concurrent_replacement_and_lookup_preserve_valid_rates()
    {
        var cache = new ModelPricingSnapshotCache();
        cache.ReplaceSnapshot("one", [Price("one", "model", 1m)]);
        Parallel.For(0, 200, index =>
        {
            if (index % 2 == 0)
                cache.ReplaceSnapshot("one", [Price("one", "model", 2m)]);
            else
            {
                var price = Assert.IsType<ModelPricing>(cache.GetPricing("one", "model"));
                Assert.True(price.InputPricePerMillionTokens is 1m or 2m);
            }
        });
    }

    private static ModelPricing Price(string provider, string model, decimal rate) => new()
    {
        Provider = provider, Model = model,
        InputPricePerMillionTokens = rate, OutputPricePerMillionTokens = rate
    };
}
