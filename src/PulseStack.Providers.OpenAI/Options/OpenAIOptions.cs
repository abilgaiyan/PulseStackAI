using PulseStack.Abstractions.Models;
namespace PulseStack.Providers.OpenAI.Options;

public sealed class OpenAIOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = "gpt-4o-mini";

    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];
    private readonly List<NamedModelRegistration> _namedModels = [];

    public IReadOnlyCollection<NamedModelRegistration> NamedModels => _namedModels.AsReadOnly();

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        _namedModels.Add(new NamedModelRegistration(name, "OpenAI", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
