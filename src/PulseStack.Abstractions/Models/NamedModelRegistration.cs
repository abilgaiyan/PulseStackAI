namespace PulseStack.Abstractions.Models;

/// <summary>
/// An application-defined name for a provider model, independent of persistent asset identity.
/// </summary>
public sealed record NamedModelRegistration
{
    public NamedModelRegistration(string name, string provider, string model)
        : this(name, provider, model, new ModelExecutionSettings())
    {
    }

    public NamedModelRegistration(string name, string provider, string model, ModelExecutionSettings settings)
        : this(name, provider, model, settings, null)
    {
    }

    public NamedModelRegistration(string name, string provider, string model, ModelExecutionSettings settings, ProviderModelConfiguration? configuration)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        if (configuration is not null && !string.Equals(provider, configuration.Provider, StringComparison.Ordinal))
            throw new ArgumentException("Configuration owner must match the model provider.", nameof(configuration));

        Configuration = configuration;
        Name = name;
        Provider = provider;
        Model = model;
        Settings = settings;
    }

    public string Name { get; }

    public string Provider { get; }

    public string Model { get; }

    public ModelExecutionSettings Settings { get; }

    public ProviderModelConfiguration? Configuration { get; }
}
