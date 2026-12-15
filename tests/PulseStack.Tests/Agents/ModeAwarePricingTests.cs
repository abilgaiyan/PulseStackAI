using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ModeAwarePricingTests
{
    [Theory]
    [InlineData(ModelPricingMode.Automatic)]
    [InlineData(ModelPricingMode.Configured)]
    [InlineData(ModelPricingMode.Disabled)]
    public void Composed_resolver_enforces_mode_for_configured_model(ModelPricingMode mode)
    {
        var services = new ServiceCollection();
        services.AddPulseStackAgents();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-key";
            options.Model = "vendor/model";
            if (mode == ModelPricingMode.Configured)
                options.Pricing.UseConfigured(2m, 2m);
            else if (mode == ModelPricingMode.Disabled)
                options.Pricing.Disable();
        });
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ModelPricingSnapshotCache>().ReplaceSnapshot("OpenRouter",
        [
            Price("vendor/model"),
            Price("vendor/other")
        ]);
        var resolver = provider.GetRequiredService<ExecutionCostResolver>();
        var usage = Usage("vendor/model");
        var cost = resolver.Resolve(usage);
        if (mode == ModelPricingMode.Disabled)
            Assert.Null(cost);
        else
            Assert.Equal(mode == ModelPricingMode.Configured ? 0.000014m : 0.000007m,
                Assert.IsType<AICost>(cost).TotalCost);

        Assert.Equal(0.000007m, resolver.Resolve(Usage("vendor/other"))!.TotalCost);
        var reported = new AICost
        {
            Source = AICostSource.ProviderReported, ReportedTotalCost = 0m
        };
        Assert.Same(reported, resolver.Resolve(usage, reported));
    }

    private static ModelPricing Price(string model) => new()
    {
        Provider = "OpenRouter", Model = model,
        InputPricePerMillionTokens = 1m, OutputPricePerMillionTokens = 1m
    };

    private static AIUsage Usage(string model) => new()
    {
        Provider = "openrouter", Model = model, PromptTokens = 5, CompletionTokens = 2
    };
}
