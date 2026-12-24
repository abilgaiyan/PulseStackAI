using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.Models;

public sealed class OpenAICompatibleModelCatalogSource : IModelCatalogSource, INamedModelSource
{
    private readonly string _providerName;
    private readonly IOptionsMonitor<OpenAICompatibleOptions> _options;

    public OpenAICompatibleModelCatalogSource(
        string providerName,
        IOptionsMonitor<OpenAICompatibleOptions> options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);

        _providerName = providerName;
        _options = options;
    }

    public IReadOnlyCollection<NamedModelRegistration> GetNamedModels()
        => _options.Get(_providerName).BuildNamedModels(_providerName);

    public IReadOnlyCollection<ProviderModelDescriptor> GetModels()
    {
        var options = _options.Get(_providerName);

        return new[] { options.Model }
            .Concat(options.AvailableModels)
            .Concat(options.BuildNamedModels(_providerName).Select(model => model.Model))
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(model => new ProviderModelDescriptor(_providerName, model))
            .ToArray();
    }
}
