using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class OpenRouterPricingConfigurationTests
{
    [Theory]
    [InlineData(ModelPricingMode.Automatic)]
    [InlineData(ModelPricingMode.Configured)]
    [InlineData(ModelPricingMode.Disabled)]
    public void Options_overload_preserves_provider_and_pricing_configuration(ModelPricingMode mode)
    {
        var services = new ServiceCollection();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-key";
            options.Model = "vendor/model";
            options.Endpoint = "https://example.invalid/api/v1";
            if (mode == ModelPricingMode.Configured)
                options.Pricing.UseConfigured(1m, 2m, "EUR");
            else if (mode == ModelPricingMode.Disabled)
                options.Pricing.Disable();
            else
                options.Pricing.UseAutomatic();
        });
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OpenRouterOptions>>().Value;
        Assert.Equal("offline-key", options.ApiKey);
        Assert.Equal("vendor/model", options.Model);
        Assert.Equal("https://example.invalid/api/v1", options.Endpoint);
        Assert.Equal(mode, options.Pricing.Mode);
        if (mode == ModelPricingMode.Configured)
        {
            var pricing = options.Pricing.GetConfiguredPricing("OpenRouter", options.Model)!;
            Assert.Equal(1m, pricing.InputPricePerMillionTokens);
            Assert.Equal(2m, pricing.OutputPricePerMillionTokens);
            Assert.Equal("EUR", pricing.Currency);
        }
        Assert.Single(provider.GetServices<IModelPricingSource>());
    }

    [Fact]
    public void Legacy_registration_preserves_default_model()
    {
        var services = new ServiceCollection();
        services.UseOpenRouter("offline-key");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OpenRouterOptions>>().Value;
        Assert.Equal("offline-key", options.ApiKey);
        Assert.Equal("deepseek/deepseek-chat-v3-0324", options.Model);
        Assert.Equal(ModelPricingMode.Automatic, options.Pricing.Mode);
    }

    [Theory]
    [InlineData("", "vendor/model")]
    [InlineData("offline-key", " ")]
    public void Options_overload_rejects_missing_required_configuration(string key, string model)
    {
        var services = new ServiceCollection();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = key;
            options.Model = model;
        });
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() =>
        {
            _ = provider.GetRequiredService<IOptions<OpenRouterOptions>>().Value;
        });
    }
}
