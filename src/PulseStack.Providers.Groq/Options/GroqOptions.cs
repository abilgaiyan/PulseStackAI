using PulseStack.Abstractions.Models;
namespace PulseStack.Providers.Groq.Options;

public sealed class GroqOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } =
        "llama-3.3-70b-versatile";

    public string Endpoint { get; set; } =
        "https://api.groq.com/openai/v1";

    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "Groq", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
