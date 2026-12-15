using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;

namespace PulseStack.Core.Assets;

public sealed class ModelAssetFactory
{
    private readonly IModelCatalog _modelCatalog;

    public ModelAssetFactory(IModelCatalog modelCatalog)
    {
        ArgumentNullException.ThrowIfNull(modelCatalog);

        _modelCatalog = modelCatalog;
    }

    /// <summary>Resolves a named registration at authoring time using an explicit asset identity.</summary>
    public ModelAsset CreateNamed(AssetId id, string name, INamedModelCatalog catalog)
    {
        id.EnsureValid();
        ArgumentNullException.ThrowIfNull(catalog);
        var registration = catalog.Resolve(name);
        return Create(id, new ModelAssetOptions(registration.Provider, registration.Model)
        {
            Settings = registration.Settings
        });
    }

    /// <summary>Resolves a named model using a stable configuration identity regardless of its settings.</summary>
    public ModelAsset CreateNamedConfiguration(AssetId id, string name, INamedModelCatalog catalog)
    {
        id.EnsureValid();
        ArgumentNullException.ThrowIfNull(catalog);
        var registration = catalog.Resolve(name);
        return CreateConfiguration(id, new ModelAssetOptions(registration.Provider, registration.Model)
        {
            Settings = registration.Settings
        });
    }

    /// <summary>Creates an explicitly identified configuration, even when all settings are unspecified.</summary>
    public ModelAsset CreateConfiguration(AssetId id, ModelAssetOptions options) =>
        CreateCore(id, options, configurationIdentity: true);

    public ModelAsset Create(ModelAssetOptions options) =>
        Create(AssetId.New(), options);

    public ModelAsset Create(AssetId id, ModelAssetOptions options) =>
        CreateCore(id, options, configurationIdentity: false);

    private ModelAsset CreateCore(AssetId id, ModelAssetOptions options, bool configurationIdentity)
    {
        id.EnsureValid();
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Model);

        if (!_modelCatalog.Contains(options.Provider, options.Model))
        {
            throw new ArgumentException(
                $"The model '{options.Model}' is not registered for provider '{options.Provider}'.",
                nameof(options));
        }

        return new ModelAsset(
            id,
            new AssetUrn(configurationIdentity || options.Settings.Temperature.HasValue || options.Settings.MaxOutputTokens.HasValue
                ? $"urn:pulsestack:model:configuration:{id.Value:D}"
                : $"urn:pulsestack:model:{options.Provider}:{options.Model}"),
            options);
    }
}
