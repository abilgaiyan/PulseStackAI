using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Models;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Models;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class NamedModelCatalogTests
{
    [Fact]
    public void Resolves_names_case_insensitively_and_preserves_provider_identity()
    {
        var research = new NamedModelRegistration("research", "OpenRouter", "model");
        var extraction = new NamedModelRegistration("extraction", "OpenRouter", "model");
        var catalog = new NamedModelCatalog([research, extraction]);
        Assert.Same(research, catalog.Resolve("RESEARCH"));
        Assert.Same(extraction, catalog.Resolve("extraction"));
        Assert.Equal(2, catalog.GetModels().Count);
    }

    [Theory]
    [InlineData("research")]
    [InlineData("RESEARCH")]
    public void Rejects_duplicate_names_across_providers(string duplicate)
    {
        var first = new NamedModelRegistration("research", "OpenAI", "model");
        var second = new NamedModelRegistration(duplicate, "OpenRouter", "other");
        var error = Assert.Throws<ArgumentException>(() => new NamedModelCatalog([first, second]));
        Assert.Contains(duplicate, error.Message);
    }

    [Fact]
    public void Unknown_name_has_explicit_diagnostic()
    {
        var catalog = new NamedModelCatalog([]);
        Assert.Empty(catalog.GetModels());
        var error = Assert.Throws<InvalidOperationException>(() => catalog.Resolve("missing"));
        Assert.Contains("missing", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Invalid_lookup_is_rejected(string? name)
    {
        var catalog = new NamedModelCatalog([]);
        Assert.ThrowsAny<ArgumentException>(() => catalog.Resolve(name!));
    }

    [Fact]
    public void Catalog_snapshots_registration_collection()
    {
        var registration = new NamedModelRegistration("research", "OpenAI", "model");
        var registrations = new List<NamedModelRegistration> { registration };
        var catalog = new NamedModelCatalog(registrations);
        registrations.Clear();
        Assert.Same(registration, catalog.Resolve("research"));
    }

    [Fact]
    public void Core_composition_resolves_singleton_named_catalog()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        var registration = new NamedModelRegistration("research", "OpenRouter", "model");
        services.AddSingleton(registration);
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        Assert.Same(registration, catalog.Resolve("research"));
        Assert.Same(catalog, provider.GetRequiredService<INamedModelCatalog>());
        Assert.Empty(provider.GetRequiredService<IModelCatalog>().GetModels());
    }

    [Fact]
    public void Core_composition_supports_empty_named_catalog()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetRequiredService<INamedModelCatalog>().GetModels());
    }
}
