using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Persistence.AIAssets.Serialization;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Persistence.AIAssets.Mapping;
using PulseStack.Providers.OpenAI.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Assets;

public sealed class ConfiguredModelPersistenceTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(0f, null)]
    [InlineData(null, 1024)]
    [InlineData(0.3f, 4096)]
    public void Configuration_roundtrips_without_registration(float? temperature, int? tokens)
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenAI(o => { o.ApiKey = "offline"; o.Model = "shared"; });
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ModelAssetFactory>();
        var id = AssetId.New();
        var asset = factory.CreateConfiguration(id, new ModelAssetOptions("OpenAI", "shared")
        {
            Settings = new ModelExecutionSettings(temperature, tokens)
        });
        var mapper = new AIAssetDocumentMapper();
        var codec = new AIAssetDocumentCodec();
        var json = codec.SerializeToString(mapper.ToDocument(asset));
        var restored = Assert.IsType<ModelAsset>(mapper.FromDocument(codec.Deserialize(json)));
        Assert.Equal(asset.Id, restored.Id);
        Assert.Equal(asset.Urn, restored.Urn);
        Assert.Equal(asset.Version, restored.Version);
        Assert.Equal(asset.Options, restored.Options);
        Assert.Equal(json, codec.SerializeToString(mapper.ToDocument(restored)));
        Assert.Equal(asset.Urn, factory.CreateConfiguration(id, new ModelAssetOptions("OpenAI", "shared")).Urn);
    }
}
