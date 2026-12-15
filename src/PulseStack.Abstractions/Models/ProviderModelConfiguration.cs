using System.Text.Json;

namespace PulseStack.Abstractions.Models;

/// <summary>
/// Immutable provider-owned model configuration. The provider interprets the
/// versioned payload; framework consumers must not interpret its fields.
/// Payloads must not contain credentials or other secrets.
/// </summary>
public sealed record ProviderModelConfiguration
{
    public ProviderModelConfiguration(string provider, int version, string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        using var document = JsonDocument.Parse(payload);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Provider configuration must be a JSON object.", nameof(payload));

        Provider = provider;
        Version = version;
        Payload = payload;
    }

    public string Provider { get; }

    public int Version { get; }

    public string Payload { get; }
}
