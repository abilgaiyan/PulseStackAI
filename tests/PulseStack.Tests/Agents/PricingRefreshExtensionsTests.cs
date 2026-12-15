using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class PricingRefreshExtensionsTests
{
    [Theory]
    [InlineData(ModelPricingMode.Automatic, false, true)]
    [InlineData(ModelPricingMode.Configured, false, false)]
    [InlineData(ModelPricingMode.Disabled, false, false)]
    [InlineData(ModelPricingMode.Disabled, true, true)]
    [InlineData(ModelPricingMode.Configured, true, true)]
    public async Task Refresh_honors_declared_model_configuration(
        ModelPricingMode mode, bool otherModel, bool expectedRefresh)
    {
        using var handler = new Handler();
        using var http = new HttpClient(handler);
        var services = new ServiceCollection();
        services.AddSingleton(http);
        services.AddPulseStackAgents();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-key";
            options.Model = "vendor/model";
            if (otherModel)
                options.AvailableModels = ["vendor/model", "vendor/other"];
            if (mode == ModelPricingMode.Configured)
                options.Pricing.UseConfigured(2m, 2m);
            else if (mode == ModelPricingMode.Disabled)
                options.Pricing.Disable();
        });
        using var provider = services.BuildServiceProvider();
        Assert.Equal(0, handler.Calls);
        await provider.RefreshModelPricingAsync();
        Assert.Equal(expectedRefresh ? 1 : 0, handler.Calls);
        var cache = provider.GetRequiredService<ModelPricingSnapshotCache>();
        Assert.Equal(expectedRefresh, cache.GetPricing("OpenRouter", "vendor/model") is not null);
        if (!expectedRefresh)
            return;

        var previous = cache.GetSnapshotPublishedAt("OpenRouter");
        handler.Fail = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => provider.RefreshModelPricingAsync());
        Assert.Equal(previous, cache.GetSnapshotPublishedAt("OpenRouter"));
        Assert.NotNull(cache.GetPricing("OpenRouter", "vendor/model"));
    }

    [Fact]
    public async Task Refresh_without_sources_completes_and_precancellation_propagates()
    {
        var services = new ServiceCollection();
        services.AddPulseStackAgents();
        using var provider = services.BuildServiceProvider();
        await provider.RefreshModelPricingAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.RefreshModelPricingAsync(cancellation.Token));
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(
                Fail ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"vendor/model","pricing":{"prompt":"0.000001","completion":"0.000002"}}]}""")
            });
        }
    }
}
