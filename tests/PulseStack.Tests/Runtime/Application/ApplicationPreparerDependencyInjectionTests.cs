using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Realization.Application;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Agents.Runtime.Application;
using Xunit;

namespace PulseStack.Tests.Runtime.Application;

public sealed class ApplicationPreparerDependencyInjectionTests
{
    [Fact]
    public void AddPulseStackAgents_ShouldRegisterApplicationPreparerOnceAsScoped()
    {
        var services = new ServiceCollection();

        services.AddPulseStackAgents();
        services.AddPulseStackAgents();

        var descriptor = Assert.Single(
            services,
            candidate => candidate.ServiceType == typeof(IApplicationPreparer));

        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(ApplicationPreparer), descriptor.ImplementationType);
    }

    [Fact]
    public void AddPulseStackAgents_ShouldPreservePriorCustomApplicationPreparerRegistration()
    {
        var services = new ServiceCollection();
        services.AddScoped<IApplicationPreparer, CustomApplicationPreparer>();

        services.AddPulseStackAgents();
        services.AddPulseStackAgents();

        var descriptor = Assert.Single(
            services,
            candidate => candidate.ServiceType == typeof(IApplicationPreparer));

        Assert.Equal(typeof(CustomApplicationPreparer), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<CustomApplicationPreparer>(
            scope.ServiceProvider.GetRequiredService<IApplicationPreparer>());
    }

    [Fact]
    public void ApplicationPreparer_ShouldBeSharedWithinScopeAndIndependentAcrossScopes()
    {
        var registeredServices = new ServiceCollection();
        registeredServices.AddPulseStackAgents();
        var descriptor = Assert.Single(
            registeredServices,
            candidate => candidate.ServiceType == typeof(IApplicationPreparer));

        // Validate the actual default descriptor in isolation. Preparation
        // requires only loading and realization, never an invocation authority.
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<IAIAssetGraphLoader, StubGraphLoader>();
        services.AddScoped<IApplicationRealizer, StubRealizer>();
        services.Add(descriptor);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
        using var scopeA = provider.CreateScope();
        using var scopeB = provider.CreateScope();

        var preparerA1 = scopeA.ServiceProvider.GetRequiredService<IApplicationPreparer>();
        var preparerA2 = scopeA.ServiceProvider.GetRequiredService<IApplicationPreparer>();
        var preparerB = scopeB.ServiceProvider.GetRequiredService<IApplicationPreparer>();

        Assert.IsType<ApplicationPreparer>(preparerA1);
        Assert.Same(preparerA1, preparerA2);
        Assert.NotSame(preparerA1, preparerB);
        Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IApplicationPreparer>());
    }

    private sealed class CustomApplicationPreparer : IApplicationPreparer
    {
        public Task<ApplicationPreparationResult> PrepareAsync(
            AssetDefinitionKey projectKey,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubGraphLoader : IAIAssetGraphLoader
    {
        public ValueTask<AIAssetGraphLoadResult> LoadAsync(
            AssetDefinitionKey rootKey,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubRealizer : IApplicationRealizer
    {
        public Task<ApplicationRealizationResult> RealizeAsync(
            AIAssetGraph graph,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
