using PulseStack.Abstractions.Runtime.Costing;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ModelPricingOptionsTests
{
    [Fact]
    public void Default_mode_is_automatic()
    {
        var options = new ModelPricingOptions();
        Assert.Equal(ModelPricingMode.Automatic, options.Mode);
        Assert.Null(options.GetConfiguredPricing("provider", "model"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Configured_rates_preserve_identity_currency_and_zero(bool free)
    {
        var options = new ModelPricingOptions();
        options.UseConfigured(free ? 0m : 1.25m, free ? 0m : 5m, "EUR");
        Assert.Equal(ModelPricingMode.Configured, options.Mode);
        var pricing = options.GetConfiguredPricing("provider", "model")!;
        Assert.Equal("provider", pricing.Provider);
        Assert.Equal("model", pricing.Model);
        Assert.Equal("EUR", pricing.Currency);
        Assert.Equal(free ? 0m : 1.25m, pricing.InputPricePerMillionTokens);
        Assert.Equal(free ? 0m : 5m, pricing.OutputPricePerMillionTokens);
    }

    [Fact]
    public void Mode_changes_do_not_expose_previous_configured_rates()
    {
        var options = new ModelPricingOptions();
        options.UseConfigured(1m, 2m);
        options.Disable();
        Assert.Equal(ModelPricingMode.Disabled, options.Mode);
        Assert.Null(options.GetConfiguredPricing("provider", "model"));
        options.UseAutomatic();
        Assert.Equal(ModelPricingMode.Automatic, options.Mode);
        Assert.Null(options.GetConfiguredPricing("provider", "model"));
    }

    [Theory]
    [InlineData(-1, 2, "USD")]
    [InlineData(1, -2, "USD")]
    [InlineData(1, 2, " ")]
    public void Invalid_configuration_preserves_previous_rates(int input, int output, string currency)
    {
        var options = new ModelPricingOptions();
        options.UseConfigured(3m, 4m, "EUR");
        Assert.ThrowsAny<ArgumentException>(() => options.UseConfigured(input, output, currency));
        Assert.Equal(ModelPricingMode.Configured, options.Mode);
        var pricing = options.GetConfiguredPricing("provider", "model")!;
        Assert.Equal(3m, pricing.InputPricePerMillionTokens);
        Assert.Equal(4m, pricing.OutputPricePerMillionTokens);
        Assert.Equal("EUR", pricing.Currency);
    }
}
