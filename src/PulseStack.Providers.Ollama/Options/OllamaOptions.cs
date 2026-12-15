using PulseStack.Abstractions.Models;
namespace PulseStack.Providers.Ollama.Options;

public sealed class OllamaOptions
{
    public string Endpoint { get; set; } =
        "http://localhost:11434";

    public string Model { get; set; } =
        "llama3";

    public string ApiKey { get; set; } = string.Empty;

    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "Ollama", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
