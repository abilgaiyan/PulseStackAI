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
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        Name = name;
        Provider = provider;
        Model = model;
        Settings = settings;
    }

    public string Name { get; }

    public string Provider { get; }

    public string Model { get; }

    public ModelExecutionSettings Settings { get; }
}
