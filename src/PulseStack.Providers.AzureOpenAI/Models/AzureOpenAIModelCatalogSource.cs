using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.AzureOpenAI.Options;

namespace PulseStack.Providers.AzureOpenAI.Models;

public sealed class AzureOpenAIModelCatalogSource : IModelCatalogSource, INamedModelSource
{
    private const string ProviderName = "AzureOpenAI";

    private readonly AzureOpenAIOptions _options;

    public AzureOpenAIModelCatalogSource(
        IOptions<AzureOpenAIOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
    }

    public IReadOnlyCollection<NamedModelRegistration> GetNamedModels()
        => _options.NamedModels;

    public IReadOnlyCollection<ProviderModelDescriptor> GetModels()
    {
        var models = _options.AvailableDeployments.Count == 0
            ? new[] { _options.Deployment }
            : _options.AvailableDeployments.Where(model => !string.IsNullOrWhiteSpace(model));

        return models.Concat(_options.NamedModels.Select(model => model.Model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(model => new ProviderModelDescriptor(ProviderName, model))
            .ToArray();
    }
}
