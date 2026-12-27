using PulseStack.Abstractions.Assets;

namespace PulseStack.Core.Assets;

public sealed class ToolAssetFactory
{
    public ToolAsset Create(ToolAssetOptions options)
        => Create(AssetId.New(), options);

    /// <summary>Creates a Tool asset with a caller-chosen identity, for definitions declared in code.</summary>
    public ToolAsset Create(AssetId id, ToolAssetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Description);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Category);

        return new ToolAsset(
            id,
            UrnFor(id),
            options);
    }

    /// <summary>The reference a Tool asset created with <paramref name="id"/> will have.</summary>
    public static AssetReference ReferenceFor(AssetId id)
        => new(AssetType.Tool, id, UrnFor(id), AssetVersion.Initial);

    private static AssetUrn UrnFor(AssetId id)
        => new($"urn:pulsestack:tool:{id}");
}
