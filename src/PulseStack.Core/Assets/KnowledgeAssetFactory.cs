using PulseStack.Abstractions.Assets;

namespace PulseStack.Core.Assets;

public sealed class KnowledgeAssetFactory
{
    public KnowledgeAsset Create(KnowledgeAssetOptions options)
        => Create(AssetId.New(), options);

    /// <summary>Creates a Knowledge asset with a caller-chosen identity, for definitions declared in code.</summary>
    public KnowledgeAsset Create(AssetId id, KnowledgeAssetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Description);

        return new KnowledgeAsset(
            id,
            UrnFor(id),
            options);
    }

    /// <summary>The reference a Knowledge asset created with <paramref name="id"/> will have.</summary>
    public static AssetReference ReferenceFor(AssetId id)
        => new(AssetType.Knowledge, id, UrnFor(id), AssetVersion.Initial);

    private static AssetUrn UrnFor(AssetId id)
        => new($"urn:pulsestack:knowledge:{id}");
}
