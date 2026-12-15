using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.Models;

public sealed class OpenAIModelCatalogSource : IModelCatalogSource, INamedModelSource
{
    private const string ProviderName = "OpenAI";

    private readonly OpenAIOptions _options;

    public OpenAIModelCatalogSource(
        IOptions<OpenAIOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
    }

    public IReadOnlyCollection<NamedModelRegistration> GetNamedModels()
        => _options.NamedModels;

    public IReadOnlyCollection<ProviderModelDescriptor> GetModels()
    {
        var models = _options.AvailableModels.Count == 0
            ? new[] { _options.Model }
            : _options.AvailableModels.Where(model => !string.IsNullOrWhiteSpace(model));

        return models.Concat(_options.NamedModels.Select(model => model.Model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(model => new ProviderModelDescriptor(ProviderName, model))
            .ToArray();
    }
}
