using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Core.Chat;
using PulseStack.Core.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class ProviderPluginRegistrationTests
{
    [Fact]
    public void Registers_custom_factory_and_model_catalog()
    {
        var factory = new TestChatClientFactory();
        var modelCatalog = new TestModelCatalogSource();
        var services = new ServiceCollection();

        services.AddPulseStackProvider(
            "Acme",
            _ => factory,
            _ => modelCatalog);

        using var provider = services.BuildServiceProvider();
        var registration = Assert.Single(provider.GetServices<ChatClientFactoryRegistration>());

        Assert.Equal("Acme", registration.Provider);
        Assert.Same(factory, registration.Factory);
        Assert.Same(modelCatalog, Assert.Single(provider.GetServices<IModelCatalogSource>()));
        Assert.Same(factory, new ChatClientFactoryRegistry([registration]).Resolve("acme"));
    }

    [Fact]
    public void Rejects_duplicate_provider_names_case_insensitively()
    {
        var services = new ServiceCollection();
        services.AddPulseStackProvider("Acme", _ => new TestChatClientFactory(), _ => new TestModelCatalogSource());

        var error = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackProvider("acme", _ => new TestChatClientFactory(), _ => new TestModelCatalogSource()));

        Assert.Contains("Provider names must be unique", error.Message);
    }

    private sealed class TestChatClientFactory : IChatClientFactory
    {
        public Microsoft.Extensions.AI.IChatClient Create(string model)
            => throw new NotSupportedException();
    }

    private sealed class TestModelCatalogSource : IModelCatalogSource
    {
        public IReadOnlyCollection<ProviderModelDescriptor> GetModels()
            => [new ProviderModelDescriptor("Acme", "test-model")];
    }
}
