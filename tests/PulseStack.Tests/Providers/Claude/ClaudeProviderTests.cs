using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.Claude.DependencyInjection;
using PulseStack.Providers.Claude.Factories;
using PulseStack.Providers.Claude.Models;
using PulseStack.Providers.Claude.Options;
using Xunit;

namespace PulseStack.Tests.Providers.Claude;

public sealed class ClaudeProviderTests
{
    [Fact]
    public void Catalog_returns_the_default_model_when_none_are_configured()
    {
        var source = new ClaudeModelCatalogSource(Options.Create(new ClaudeOptions()));

        source.GetModels().Should().BeEquivalentTo([new ProviderModelDescriptor("Claude", "claude-sonnet-5-5")]);
    }

    [Fact]
    public void Catalog_returns_configured_models_and_ignores_blanks()
    {
        var source = new ClaudeModelCatalogSource(Options.Create(new ClaudeOptions
        {
            AvailableModels = ["claude-sonnet-5-5", "claude-haiku-5-5", "   "]
        }));

        source.GetModels().Should().BeEquivalentTo(
        [
            new ProviderModelDescriptor("Claude", "claude-sonnet-5-5"),
            new ProviderModelDescriptor("Claude", "claude-haiku-5-5")
        ]);
    }

    [Fact]
    public void Named_models_appear_in_the_catalog()
    {
        var options = new ClaudeOptions();
        options.AddModel("fast", model => model.Id = "claude-haiku-5-5");

        var source = new ClaudeModelCatalogSource(Options.Create(options));

        source.GetModels().Should().Contain(new ProviderModelDescriptor("Claude", "claude-haiku-5-5"));
        source.GetNamedModels().Should().ContainSingle().Which.Name.Should().Be("fast");
    }

    [Fact]
    public void UseClaude_registers_the_factory_and_catalog_under_the_provider_name()
    {
        var services = new ServiceCollection();
        services.UseClaude("test-api-key");
        using var provider = services.BuildServiceProvider();

        provider.GetServices<IModelCatalogSource>().Should().ContainSingle()
            .Which.Should().BeOfType<ClaudeModelCatalogSource>();
        provider.GetServices<ChatClientFactoryRegistration>().Should().ContainSingle()
            .Which.Should().Match<ChatClientFactoryRegistration>(registration =>
                registration.Provider == "Claude" && registration.Factory is ClaudeChatClientFactory);
    }

    [Fact]
    public void Factory_creates_a_chat_client_without_sending_a_request()
    {
        var services = new ServiceCollection();
        services.UseClaude("test-api-key");
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ClaudeChatClientFactory>()
            .Create("claude-sonnet-5-5")
            .Should().BeAssignableTo<IChatClient>();
    }

    [Fact]
    public void Factory_accepts_a_base_url_override()
    {
        var services = new ServiceCollection();
        services.UseClaude(options =>
        {
            options.ApiKey = "test-api-key";
            options.BaseUrl = "https://gateway.example.com";
        });
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ClaudeChatClientFactory>()
            .Create("claude-sonnet-5-5")
            .Should().BeAssignableTo<IChatClient>();
    }

    [Fact]
    public void UseClaude_binds_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ApiKey"] = "from-config",
                ["Model"] = "claude-haiku-5-5"
            })
            .Build();
        var services = new ServiceCollection();
        services.UseClaude(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ClaudeOptions>>().Value;

        options.ApiKey.Should().Be("from-config");
        options.Model.Should().Be("claude-haiku-5-5");
    }
}
