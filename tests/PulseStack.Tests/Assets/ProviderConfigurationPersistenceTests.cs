using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Persistence.AIAssets.Serialization;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Persistence.AIAssets.Mapping;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using Xunit;

namespace PulseStack.Tests.Assets;

public sealed class ProviderConfigurationPersistenceTests
{
    [Fact]
    public void Model_document_rejects_mismatched_configuration_owner()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-test-key";
            options.AddModel("research", model => model.Id = "openai/test-model");
        });
        using var provider = services.BuildServiceProvider();
        var asset = provider.GetRequiredService<ModelAssetFactory>().CreateNamed(
            AssetId.New(), "research", provider.GetRequiredService<INamedModelCatalog>());
        var document = Assert.IsType<PulseStack.Abstractions.Persistence.AIAssets.Documents.ModelAssetDocument>(
            new AIAssetDocumentMapper().ToDocument(asset));
        Assert.Throws<ArgumentException>(() => document with
        {
            Configuration = new ProviderModelConfiguration("OpenAI", 1, "{}")
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void Named_model_roundtrip_preserves_configuration_and_identity(bool? routing)
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-test-key";
            options.AddConfiguredModel("research", model =>
            {
                model.Id = "openai/test-model";
                model.Temperature = 0.3f;
                model.MaxOutputTokens = 4096;
                model.Routing.AllowFallbacks = routing;
            });
        });
        using var provider = services.BuildServiceProvider();
        var authored = provider.GetRequiredService<ModelAssetFactory>().CreateNamed(
            AssetId.New(), "research", provider.GetRequiredService<INamedModelCatalog>());
        var mapper = new AIAssetDocumentMapper();
        var codec = new AIAssetDocumentCodec();
        var json = codec.SerializeToString(mapper.ToDocument(authored));
        var restored = Assert.IsType<ModelAsset>(mapper.FromDocument(codec.Deserialize(json)));
        Assert.Equal(authored.Id, restored.Id);
        Assert.Equal(authored.Urn, restored.Urn);
        Assert.Equal(authored.Version, restored.Version);
        Assert.Equal(authored.Options, restored.Options);
        Assert.Equal(json, codec.SerializeToString(mapper.ToDocument(restored)));
        Assert.DoesNotContain("offline-test-key", json, StringComparison.Ordinal);
        if (routing.HasValue)
        {
            Assert.NotNull(restored.Options.Configuration);
            Assert.Contains("providerConfiguration", json, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(restored.Options.Configuration);
            Assert.DoesNotContain("providerConfiguration", json, StringComparison.Ordinal);
        }
    }
}
