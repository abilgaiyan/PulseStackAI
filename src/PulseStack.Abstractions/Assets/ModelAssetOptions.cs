using PulseStack.Abstractions.Models;

namespace PulseStack.Abstractions.Assets;

public sealed record ModelAssetOptions(
    string Provider,
    string Model)
{
    public ProviderModelConfiguration? Configuration { get; init; }

    private readonly ModelExecutionSettings _settings = new();

    public ModelExecutionSettings Settings
    {
        get => _settings;
        init => _settings = value ?? throw new ArgumentNullException(nameof(value));
    }
}
