namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class AICost
{
    /// <summary>True when the estimate covers only part of the execution.</summary>
    public bool IsPartial { get; init; }

    public AICostSource Source { get; init; }

    public decimal PromptCost { get; init; }

    public decimal CompletionCost { get; init; }

    /// <summary>Provider-reported total, when available independently of the token cost breakdown.</summary>
    public decimal? ReportedTotalCost { get; init; }

    public decimal TotalCost =>
        ReportedTotalCost ?? (PromptCost + CompletionCost);

    public string Currency { get; init; }
        = "USD";
}
