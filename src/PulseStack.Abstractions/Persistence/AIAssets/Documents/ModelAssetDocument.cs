using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Persistence.AIAssets.Schema;

namespace PulseStack.Abstractions.Persistence.AIAssets.Documents;

public sealed record ModelAssetDocument : AIAssetDocument
{
    public ModelAssetDocument(
        AIAssetSchemaVersion schemaVersion,
        AIAssetIdentityDocument identity,
        AIAssetMetadataDocument metadata,
        AIAssetLifecycleDocument lifecycle,
        string provider,
        string model,
        IEnumerable<AIAssetReferenceDocument>? references = null,
        IEnumerable<AIAssetDependencyDocument>? dependencies = null)
        : base(
            schemaVersion,
            AIAssetDocumentType.Model,
            identity,
            metadata,
            lifecycle,
            references,
            dependencies)
    {
        Provider = provider;
        Model = model;
    }

    private readonly ProviderModelConfiguration? _configuration;

    public ProviderModelConfiguration? Configuration
    {
        get => _configuration;
        init
        {
            if (value is not null && !string.Equals(Provider, value.Provider, StringComparison.Ordinal))
                throw new ArgumentException("Configuration owner must match the model provider.", nameof(value));

            _configuration = value;
        }
    }

    private readonly ModelExecutionSettings _settings = new();

    public ModelExecutionSettings Settings
    {
        get => _settings;
        init => _settings = value ?? throw new ArgumentNullException(nameof(value));
    }

    public string Provider { get; }

    public string Model { get; }
}
