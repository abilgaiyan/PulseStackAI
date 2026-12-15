namespace PulseStack.Abstractions.Models;

/// <summary>Configuration for an application-defined model registration.</summary>
public sealed class NamedModelOptions
{
    public string Id { get; set; } = string.Empty;

    public float? Temperature { get; set; }

    public int? MaxOutputTokens { get; set; }
}
