using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Runtime.Realization;
using PulseStack.Providers.OpenAI.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Assets;

public sealed class NamedModelAssetCompositionTests
{
    [Fact]
    public void Named_model_composes_and_realizes_using_existing_contracts()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o =>
        {
            o.ApiKey = "offline";
            o.AddModel("research", m => m.Id = "gpt-4.1");
        });
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        var id = AssetId.New();
        var asset = factory.CreateNamed(id, "RESEARCH", catalog);
        var direct = factory.Create(id, new ModelAssetOptions("OpenAI", "gpt-4.1"));
        Assert.Equal(id, asset.Id);
        Assert.Equal(direct.Urn, asset.Urn);
        Assert.Equal(direct.Options, asset.Options);
        Assert.Equal(direct.Version, asset.Version);
        using var client = provider.GetRequiredService<ModelRealizer>().Realize(asset);
        Assert.NotNull(client);
    }

    [Fact]
    public void Unknown_name_fails_before_asset_creation()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        Assert.Throws<InvalidOperationException>(() => factory.CreateNamed(AssetId.New(), "missing", catalog));
    }

    [Fact]
    public void Manual_registration_cannot_bypass_model_availability()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.AddSingleton(new NamedModelRegistration("research", "OpenAI", "unavailable"));
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var catalog = provider.GetRequiredService<INamedModelCatalog>();
        Assert.Throws<ArgumentException>(() => factory.CreateNamed(AssetId.New(), "research", catalog));
    }
}
