using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Persistence.AIAssets.Documents;
using PulseStack.Abstractions.Persistence.AIAssets.Schema;
using PulseStack.Abstractions.Persistence.AIAssets.Serialization;
using Xunit;

namespace PulseStack.Tests.Persistence.AIAssets.Mapping;

public sealed class ModelSettingsCodecTests
{
    private static ModelAssetDocument Create() => new(
        AIAssetSchemaVersion.V1,
        new AIAssetIdentityDocument { Id = Guid.NewGuid().ToString(), Urn = "urn:pulsestack:model:test", Version = "1.0.0" },
        new AIAssetMetadataDocument("test"), AIAssetLifecycleDocument.Draft, "OpenAI", "test");

    [Fact]
    public void Unspecified_settings_preserve_legacy_json()
    {
        var codec = new AIAssetDocumentCodec();
        var json = codec.SerializeToString(Create());
        Assert.DoesNotContain("\"settings\"", json);
        var restored = Assert.IsType<ModelAssetDocument>(codec.Deserialize(json));
        Assert.Equal(new ModelExecutionSettings(), restored.Settings);
        Assert.Equal(json, codec.SerializeToString(restored));
    }

    [Fact]
    public void Configured_settings_roundtrip_canonically()
    {
        var codec = new AIAssetDocumentCodec();
        var document = Create() with { Settings = new ModelExecutionSettings(0.3f, 4096) };
        var json = codec.SerializeToString(document);
        var restored = Assert.IsType<ModelAssetDocument>(codec.Deserialize(json));
        Assert.Equal(document.Settings, restored.Settings);
        Assert.Equal(json, codec.SerializeToString(restored));
    }

    [Theory]
    [InlineData("{\"temperature\":-1}")]
    [InlineData("{\"temperature\":1e100}")]
    [InlineData("{\"maxOutputTokens\":0}")]
    [InlineData("{\"maxOutputTokens\":1.5}")]
    [InlineData("{\"temperature\":null}")]
    [InlineData("{\"temperature\":0,\"temperature\":1}")]
    [InlineData("{\"unknown\":1}")]
    [InlineData("null")]
    public void Invalid_settings_are_rejected(string settings)
    {
        var codec = new AIAssetDocumentCodec();
        var json = codec.SerializeToString(Create());
        json = json.Insert(json.LastIndexOf('}'), ",\"settings\":" + settings);
        Assert.Throws<AIAssetDocumentCodecException>(() => codec.Deserialize(json));
    }
}
