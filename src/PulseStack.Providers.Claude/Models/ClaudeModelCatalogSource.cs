using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.Claude.Options;

namespace PulseStack.Providers.Claude.Models;

public sealed class ClaudeModelCatalogSource : IModelCatalogSource, INamedModelSource
{
    private const string ProviderName = "Claude";

    private readonly ClaudeOptions _options;

    public ClaudeModelCatalogSource(IOptions<ClaudeOptions> options)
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
