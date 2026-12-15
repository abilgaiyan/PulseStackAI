using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ModelPricingRefresherTests
{
    [Fact]
    public async Task Refresh_publishes_discovered_rates()
    {
        var cache = new ModelPricingSnapshotCache();
        var price = Price("one", 2m);
        await new ModelPricingRefresher(cache).RefreshAsync(
            new Source("one", _ => Task.FromResult<IReadOnlyCollection<ModelPricing>>([price])));
        Assert.Same(price, cache.GetPricing("one", "model"));
    }

    [Fact]
    public async Task Same_provider_refreshes_are_serialized_and_other_providers_can_progress()
    {
        var cache = new ModelPricingSnapshotCache();
        var refresher = new ModelPricingRefresher(cache);
        var old = Price("one", 1m);
        cache.ReplaceSnapshot("one", [old]);
        var pending = new TaskCompletionSource<IReadOnlyCollection<ModelPricing>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var first = refresher.RefreshAsync(new Source("one", _ => pending.Task));
        var next = Price("ONE", 3m);
        var secondCalled = false;
        var second = refresher.RefreshAsync(new Source("ONE", _ =>
        {
            secondCalled = true;
            return Task.FromResult<IReadOnlyCollection<ModelPricing>>([next]);
        }));
        try
        {
            Assert.False(secondCalled);
            Assert.Same(old, cache.GetPricing("one", "model"));
            var other = Price("two", 4m);
            await refresher.RefreshAsync(new Source("two",
                _ => Task.FromResult<IReadOnlyCollection<ModelPricing>>([other])))
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(other, cache.GetPricing("two", "model"));
        }
        finally
        {
            pending.TrySetResult([Price("one", 2m)]);
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(secondCalled);
        Assert.Same(next, cache.GetPricing("one", "model"));
    }

    [Fact]
    public async Task Cancellation_after_discovery_prevents_publication()
    {
        var cache = new ModelPricingSnapshotCache();
        var old = Price("one", 1m);
        cache.ReplaceSnapshot("one", [old]);
        using var cancellation = new CancellationTokenSource();
        var refresher = new ModelPricingRefresher(cache);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            refresher.RefreshAsync(new Source("one", _ =>
            {
                cancellation.Cancel();
                return Task.FromResult<IReadOnlyCollection<ModelPricing>>([Price("one", 2m)]);
            }), cancellation.Token));
        Assert.Same(old, cache.GetPricing("one", "model"));
        await refresher.RefreshAsync(new Source("one",
            _ => Task.FromResult<IReadOnlyCollection<ModelPricing>>([Price("one", 3m)])));
        Assert.Equal(3m, cache.GetPricing("one", "model")!.InputPricePerMillionTokens);
    }

    [Fact]
    public async Task Precancelled_refresh_does_not_invoke_source()
    {
        var called = false;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ModelPricingRefresher(new ModelPricingSnapshotCache()).RefreshAsync(
                new Source("one", _ =>
                {
                    called = true;
                    return Task.FromResult<IReadOnlyCollection<ModelPricing>>([]);
                }), cancellation.Token));
        Assert.False(called);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_refresh_preserves_last_successful_snapshot(bool invalid)
    {
        var cache = new ModelPricingSnapshotCache();
        var refresher = new ModelPricingRefresher(cache);
        var old = Price("one", 1m);
        Assert.Null(cache.GetSnapshotPublishedAt("one"));
        await refresher.RefreshAsync(new Source("one",
            _ => Task.FromResult<IReadOnlyCollection<ModelPricing>>([old])));
        var published = cache.GetSnapshotPublishedAt("ONE");
        Assert.NotNull(published);

        var source = new Source("one", _ => invalid
            ? Task.FromResult<IReadOnlyCollection<ModelPricing>>([Price("other", 2m)])
            : Task.FromException<IReadOnlyCollection<ModelPricing>>(new HttpRequestException("offline")));
        if (invalid)
            await Assert.ThrowsAsync<ArgumentException>(() => refresher.RefreshAsync(source));
        else
            await Assert.ThrowsAsync<HttpRequestException>(() => refresher.RefreshAsync(source));

        Assert.Same(old, cache.GetPricing("one", "model"));
        Assert.Equal(published, cache.GetSnapshotPublishedAt("one"));
        await refresher.RefreshAsync(new Source("one",
            _ => Task.FromResult<IReadOnlyCollection<ModelPricing>>([])));
        Assert.Null(cache.GetPricing("one", "model"));
        Assert.NotNull(cache.GetSnapshotPublishedAt("one"));
    }

    [Fact]
    public async Task Initial_failure_leaves_pricing_unknown()
    {
        var cache = new ModelPricingSnapshotCache();
        var refresher = new ModelPricingRefresher(cache);
        await Assert.ThrowsAsync<HttpRequestException>(() => refresher.RefreshAsync(
            new Source("one", _ => Task.FromException<IReadOnlyCollection<ModelPricing>>(
                new HttpRequestException("offline")))));
        Assert.Null(cache.GetPricing("one", "model"));
        Assert.Null(cache.GetSnapshotPublishedAt("one"));
    }

    private static ModelPricing Price(string provider, decimal rate) => new()
    {
        Provider = provider, Model = "model", InputPricePerMillionTokens = rate
    };

    private sealed class Source(string provider,
        Func<CancellationToken, Task<IReadOnlyCollection<ModelPricing>>> discover) : IModelPricingSource
    {
        public string Provider => provider;
        public Task<IReadOnlyCollection<ModelPricing>> GetPricingAsync(CancellationToken cancellationToken = default)
            => discover(cancellationToken);
    }
}
