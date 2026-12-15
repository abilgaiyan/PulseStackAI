using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Providers.OpenRouter.Models;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class PricingCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Composed_refresh_supplies_execution_estimates(bool configured)
    {
        using var handler = new OfflineHandler();
        using var http = new HttpClient(handler);
        var services = new ServiceCollection();
        services.AddSingleton(http);
        if (configured)
            services.AddSingleton<IModelPricingCatalog>(new Catalog());
        services.AddPulseStackAgents();
        services.AddPulseStackAgents();
        services.UseOpenRouter("offline-key", "vendor/model");
        services.UseOpenRouter("offline-key", "vendor/model");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var cache = provider.GetRequiredService<ModelPricingSnapshotCache>();
        var refresher = provider.GetRequiredService<ModelPricingRefresher>();
        Assert.Same(cache, scope.ServiceProvider.GetRequiredService<ModelPricingSnapshotCache>());
        Assert.Same(refresher, scope.ServiceProvider.GetRequiredService<ModelPricingRefresher>());
        var source = Assert.Single(provider.GetServices<IModelPricingSource>());
        Assert.IsType<OpenRouterModelPricingSource>(source);
        var resolver = provider.GetRequiredService<ExecutionCostResolver>();
        var usage = new AIUsage
        {
            Provider = "OpenRouter", Model = "vendor/model", PromptTokens = 5, CompletionTokens = 2
        };
        Assert.Equal(0, handler.Calls);
        if (!configured)
            Assert.Null(resolver.Resolve(usage));
        await refresher.RefreshAsync(source);
        Assert.Equal(1, handler.Calls);
        Assert.NotNull(cache.GetPricing("OpenRouter", "vendor/model"));
        var cost = Assert.IsType<AICost>(resolver.Resolve(usage));
        Assert.Equal(configured ? 0.000014m : 0.000009m, cost.TotalCost);
        Assert.Equal(AICostSource.Estimated, cost.Source);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void Explicit_pricing_provider_is_preserved()
    {
        var services = new ServiceCollection();
        var custom = new ModelPricingCatalogProvider(new Catalog());
        services.AddSingleton<IModelPricingProvider>(custom);
        services.AddPulseStackAgents();
        using var provider = services.BuildServiceProvider();
        Assert.Same(custom, provider.GetRequiredService<IModelPricingProvider>());
    }

    [Fact]
    public void Default_openrouter_source_resolves_without_registered_http_client()
    {
        var services = new ServiceCollection();
        services.UseOpenRouter("offline-key", "vendor/model");
        using var provider = services.BuildServiceProvider();
        Assert.IsType<OpenRouterModelPricingSource>(
            Assert.Single(provider.GetServices<IModelPricingSource>()));
    }

    private sealed class Catalog : IModelPricingCatalog
    {
        public ModelPricing? GetPricing(string provider, string model) => new()
        {
            Provider = provider, Model = model,
            InputPricePerMillionTokens = 2m, OutputPricePerMillionTokens = 2m
        };
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"vendor/model","pricing":{"prompt":"0.000001","completion":"0.000002"}}]}""")
            });
        }
    }
}
