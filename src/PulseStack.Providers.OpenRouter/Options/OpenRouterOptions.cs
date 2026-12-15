using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Runtime.Costing;

namespace PulseStack.Providers.OpenRouter.Options;

public sealed class OpenRouterOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } =
        "openai/gpt-4.1-mini";

    public string Endpoint { get; set; } =
        "https://openrouter.ai/api/v1";

    public ModelPricingOptions Pricing { get; } = new();

    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddConfiguredModel(string name, Action<OpenRouterModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new OpenRouterModelOptions();
        configure(options);
        var configuration = options.Routing.AllowFallbacks switch
        {
            true => new ProviderModelConfiguration("OpenRouter", 1, """{"allowFallbacks":true}"""),
            false => new ProviderModelConfiguration("OpenRouter", 1, """{"allowFallbacks":false}"""),
            null => null
        };
        _namedModels.Add(new NamedModelRegistration(name, "OpenRouter", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens), configuration));
    }

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "OpenRouter", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
