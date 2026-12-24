using PulseStack.Abstractions.Models;

namespace PulseStack.Providers.OpenAI.Options;

/// <summary>
/// Options for any service that exposes an OpenAI-compatible chat completions API,
/// such as LM Studio, vLLM, LocalAI, Together or a corporate gateway.
/// </summary>
public sealed class OpenAICompatibleOptions
{
    /// <summary>Base URL of the API, for example <c>http://localhost:1234/v1</c>. Required.</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>API key. Optional: local servers often do not need one.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Default model id used for the default <c>IChatClient</c>. Required.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Additional model ids to list in the catalog.</summary>
    public IReadOnlyCollection<string> AvailableModels { get; set; } = [];

    private readonly List<(string Name, NamedModelOptions Options)> _pendingNamedModels = [];

    public void AddModel(string name, Action<NamedModelOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new NamedModelOptions();
        configure(options);
        // The provider name is only known at registration time, so it is applied when models are built.
        _pendingNamedModels.Add((name, options));
    }


    internal IReadOnlyCollection<NamedModelRegistration> BuildNamedModels(string providerName)
        => _pendingNamedModels
            .Select(p => new NamedModelRegistration(p.Name, providerName, p.Options.Id,
                new ModelExecutionSettings(p.Options.Temperature, p.Options.MaxOutputTokens)))
            .ToArray();
}
