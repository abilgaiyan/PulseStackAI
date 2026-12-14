namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class ModelPricing
{
    public string Provider { get; init; }
        = string.Empty;

    public string Model { get; init; }
        = string.Empty;

    public decimal InputPricePerMillionTokens { get; init; }

    public decimal OutputPricePerMillionTokens { get; init; }

    /// <summary>True when the known pricing includes dimensions not represented by token rates.</summary>
    public bool IsPartial { get; init; }

    public string Currency { get; init; }
        = "USD";
}
