using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenAI.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Assets;

public sealed class ConfiguredModelAssetTests
{
    [Fact]
    public void Named_configurations_preserve_settings_and_distinct_asset_identity()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o =>
        {
            o.ApiKey = "offline";
            o.AddModel("research", m => { m.Id = "shared"; m.Temperature = 0.3f; m.MaxOutputTokens = 4096; });
            o.AddModel("extraction", m => { m.Id = "shared"; m.Temperature = 0f; m.MaxOutputTokens = 1024; });
            o.AddModel("legacy", m => m.Id = "shared");
        });
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        var researchId = AssetId.New();
        var extractionId = AssetId.New();
        var research = factory.CreateNamed(researchId, "research", catalog);
        var extraction = factory.CreateNamed(extractionId, "extraction", catalog);
        Assert.Equal(researchId, research.Id);
        Assert.Equal(extractionId, extraction.Id);
        Assert.NotEqual(research.Urn, extraction.Urn);
        Assert.Equal(research.Options.Model, extraction.Options.Model);
        Assert.Equal(new ModelExecutionSettings(0.3f, 4096), research.Options.Settings);
        Assert.Equal(new ModelExecutionSettings(0f, 1024), extraction.Options.Settings);
        Assert.Equal(research.Urn, factory.CreateNamed(researchId, "RESEARCH", catalog).Urn);
        var legacy = factory.CreateNamed(AssetId.New(), "legacy", catalog);
        Assert.Equal("urn:pulsestack:model:OpenAI:shared", legacy.Urn.Value);
        Assert.Equal(new ModelExecutionSettings(), legacy.Options.Settings);
    }

    [Fact]
    public void Explicit_named_configuration_identity_survives_removal_of_settings()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o =>
        {
            o.ApiKey = "offline";
            o.AddModel("configured", m => { m.Id = "shared"; m.Temperature = 0.3f; });
            o.AddModel("defaults", m => m.Id = "shared");
        });
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        var id = AssetId.New();
        var configured = factory.CreateNamedConfiguration(id, "configured", catalog);
        var defaults = factory.CreateNamedConfiguration(id, "defaults", catalog);
        Assert.Equal(configured.Urn, defaults.Urn);
        Assert.Equal(configured.Id, defaults.Id);
        Assert.NotEqual(configured.Options, defaults.Options);
        Assert.Equal(new ModelExecutionSettings(), defaults.Options.Settings);
        Assert.NotEqual(defaults.Urn, factory.CreateNamedConfiguration(AssetId.New(), "defaults", catalog).Urn);
    }

    [Fact]
    public void Configuration_urn_cannot_collide_with_legacy_provider_model_urn()
    {
        var factory = new ModelAssetFactory(new CollisionCatalog());
        var id = AssetId.New();
        var options = new ModelAssetOptions("configuration", id.Value.ToString("D"));
        Assert.NotEqual(factory.Create(id, options).Urn, factory.CreateConfiguration(id, options).Urn);
    }

    private sealed class CollisionCatalog : IModelCatalog
    {
        public IReadOnlyCollection<ProviderModelDescriptor> GetModels() => [];
        public bool Contains(string provider, string model) => true;
    }

    [Fact]
    public void Configured_identity_is_independent_of_settings_values()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o => { o.ApiKey = "offline"; o.Model = "shared"; });
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var id = AssetId.New();
        var first = factory.Create(id, new ModelAssetOptions("OpenAI", "shared")
        {
            Settings = new ModelExecutionSettings(0f, 1024)
        });
        var second = factory.Create(id, new ModelAssetOptions("OpenAI", "shared")
        {
            Settings = new ModelExecutionSettings(0.3f, 4096)
        });
        Assert.Equal(first.Urn, second.Urn);
        Assert.NotEqual(first.Options, second.Options);
        Assert.NotEqual(first.Urn, factory.Create(AssetId.New(), first.Options).Urn);
    }
}
