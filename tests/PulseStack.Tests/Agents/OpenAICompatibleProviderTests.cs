using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Providers.OpenAI.Options;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class OpenAICompatibleProviderTests
{
    [Fact]
    public void Registers_factory_and_catalog_under_the_chosen_provider_name()
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("LMStudio", o =>
        {
            o.Endpoint = "http://localhost:1234/v1";
            o.Model = "local-model";
            o.AvailableModels = ["other-model"];
        });

        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(provider.GetServices<ChatClientFactoryRegistration>());
        Assert.Equal("LMStudio", registration.Provider);

        var models = provider.GetServices<IModelCatalogSource>().Single().GetModels();
        Assert.All(models, m => Assert.Equal("LMStudio", m.Provider));
        Assert.Contains(models, m => m.Model == "local-model");
        Assert.Contains(models, m => m.Model == "other-model");
    }

    [Fact]
    public void Factory_creates_a_client_without_an_api_key_and_without_network()
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("Local", o =>
        {
            o.Endpoint = "http://localhost:1234/v1";
            o.Model = "local-model";
        });

        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(provider.GetServices<ChatClientFactoryRegistration>());
        using var client = registration.Factory.Create("local-model");
        Assert.NotNull(client);
        Assert.NotNull(provider.GetRequiredService<IChatClient>());
    }

    [Fact]
    public void Two_endpoints_keep_independent_options()
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("First", o => { o.Endpoint = "http://one.invalid/v1"; o.Model = "a"; });
        services.UseOpenAICompatible("Second", o => { o.Endpoint = "http://two.invalid/v1"; o.Model = "b"; });

        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>();

        Assert.Equal("http://one.invalid/v1", monitor.Get("First").Endpoint);
        Assert.Equal("http://two.invalid/v1", monitor.Get("Second").Endpoint);
        Assert.Equal(
            new[] { "First", "Second" },
            provider.GetServices<ChatClientFactoryRegistration>().Select(r => r.Provider).Order().ToArray());
    }

    [Fact]
    public void Named_models_use_the_provider_name()
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("Local", o =>
        {
            o.Endpoint = "http://localhost:1234/v1";
            o.Model = "base";
            o.AddModel("fast", m => { m.Id = "small"; m.Temperature = 0.1f; });
        });

        using var provider = services.BuildServiceProvider();
        var source = provider.GetServices<IModelCatalogSource>().OfType<INamedModelSource>().Single();

        var named = Assert.Single(source.GetNamedModels());
        Assert.Equal("fast", named.Name);
        Assert.Equal("Local", named.Provider);
        Assert.Equal("small", named.Model);
    }

    [Fact]
    public void Duplicate_provider_name_is_rejected()
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("Local", o => { o.Endpoint = "http://a.invalid/v1"; o.Model = "a"; });

        var error = Assert.Throws<InvalidOperationException>(() =>
            services.UseOpenAICompatible("local", o => { o.Endpoint = "http://b.invalid/v1"; o.Model = "b"; }));
        Assert.Contains("already registered", error.Message);
    }

    [Fact]
    public void Built_in_OpenAI_provider_name_cannot_be_reused()
    {
        var services = new ServiceCollection();
        services.UseOpenAI("test-key");

        var error = Assert.Throws<InvalidOperationException>(() =>
            services.UseOpenAICompatible("OpenAI", o =>
            {
                o.Endpoint = "http://localhost:1234/v1";
                o.Model = "local-model";
            }));

        Assert.Contains("Provider names must be unique", error.Message);

        var compatibleFirst = new ServiceCollection();
        compatibleFirst.UseOpenAICompatible("openai", o =>
        {
            o.Endpoint = "http://localhost:1234/v1";
            o.Model = "local-model";
        });

        var builtInError = Assert.Throws<InvalidOperationException>(() =>
            compatibleFirst.UseOpenAI("test-key"));
        Assert.Contains("Provider names must be unique", builtInError.Message);
    }

    [Theory]
    [InlineData("", "model")]
    [InlineData("not a url", "model")]
    [InlineData("http://localhost:1234/v1", "")]
    public void Invalid_options_fail_validation(string endpoint, string model)
    {
        var services = new ServiceCollection();
        services.UseOpenAICompatible("Local", o => { o.Endpoint = endpoint; o.Model = model; });

        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>();

        Assert.Throws<OptionsValidationException>(() => monitor.Get("Local"));
    }
}
