using PulseStack.Abstractions.Models;
namespace PulseStack.Providers.Gemini.Options;

public sealed class GeminiOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } =
        "gemini-2.0-flash";

    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];

    public bool UseLogging { get; set; }

    public bool UseOpenTelemetry { get; set; }
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "Gemini", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
