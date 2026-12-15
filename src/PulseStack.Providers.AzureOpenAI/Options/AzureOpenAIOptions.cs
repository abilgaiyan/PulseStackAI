using PulseStack.Abstractions.Models;
namespace PulseStack.Providers.AzureOpenAI.Options;

public sealed class AzureOpenAIOptions
{
    public string Endpoint { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public string Deployment { get; set; } = string.Empty;

    public IReadOnlyCollection<string> AvailableDeployments { get; set; } = [];
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "AzureOpenAI", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
