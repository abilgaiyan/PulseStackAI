using PulseStack.Abstractions.Models;

namespace PulseStack.Providers.Claude.Options;

public sealed class ClaudeOptions
{
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Default model used when an agent names the provider without a model.</summary>
    public string Model { get; set; } = "claude-sonnet-5-5";

    /// <summary>Optional. Overrides the API address, for a gateway or proxy. Defaults to the Anthropic API.</summary>
    public string? BaseUrl { get; set; }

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
        _namedModels.Add(new NamedModelRegistration(name, "Claude", options.Id,
            new ModelExecutionSettings(options.Temperature, options.MaxOutputTokens)));
    }
}
