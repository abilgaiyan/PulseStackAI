namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class AICost
{
    /// <summary>True when the estimate covers only part of the execution.</summary>
    public bool IsPartial { get; init; }

    public decimal PromptCost { get; init; }

    public decimal CompletionCost { get; init; }

    public decimal TotalCost =>
        PromptCost + CompletionCost;

    public string Currency { get; init; }
        = "USD";
}
