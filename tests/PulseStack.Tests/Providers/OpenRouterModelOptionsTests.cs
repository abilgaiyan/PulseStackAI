using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class OpenRouterModelOptionsTests
{
    [Theory]
    [InlineData(true, "{\"allowFallbacks\":true}")]
    [InlineData(false, "{\"allowFallbacks\":false}")]
    [InlineData(null, null)]
    public void Typed_registration_preserves_common_settings_and_routing(bool? routing, string? payload)
    {
        var options = new OpenRouterOptions();
        OpenRouterModelOptions? captured = null;
        options.AddConfiguredModel("research", model =>
        {
            captured = model;
            model.Id = "openai/test-model";
            model.Temperature = 0.3f;
            model.MaxOutputTokens = 4096;
            model.Routing.AllowFallbacks = routing;
        });
        captured!.Routing.AllowFallbacks = routing != true;
        var registration = Assert.Single(options.NamedModels);
        Assert.Equal("research", registration.Name);
        Assert.Equal("OpenRouter", registration.Provider);
        Assert.Equal("openai/test-model", registration.Model);
        Assert.Equal(new ModelExecutionSettings(0.3f, 4096), registration.Settings);
        if (payload is null)
            Assert.Null(registration.Configuration);
        else
            Assert.Equal(new ProviderModelConfiguration("OpenRouter", 1, payload), registration.Configuration);
    }

    [Fact]
    public void Existing_explicit_delegate_registration_remains_supported()
    {
        var options = new OpenRouterOptions();
        Action<NamedModelOptions> configure = model => model.Id = "openai/test-model";
        options.AddModel("legacy", configure);
        Assert.Null(Assert.Single(options.NamedModels).Configuration);
    }

    [Fact]
    public void Mismatched_configuration_owner_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new NamedModelRegistration(
            "research", "OpenRouter", "openai/test-model", new ModelExecutionSettings(),
            new ProviderModelConfiguration("Other", 1, "{}")));
    }
}
