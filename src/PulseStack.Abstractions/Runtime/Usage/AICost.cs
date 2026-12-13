namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class AICost
{
    /// <summary>True when the estimate covers only part of the execution.</summary>
    public bool IsPartial { get; init; }

    /// <summary>True when contributions cannot be combined into one currency.</summary>
    public bool HasCurrencyConflict { get; init; }

    /// <summary>The monetary total, or null when currencies cannot be combined.</summary>
    public decimal? MonetaryTotal => HasCurrencyConflict
        ? null
        : ReportedTotalCost ?? (PromptCost + CompletionCost);

    public AICostSource Source { get; init; }

    public decimal PromptCost { get; init; }

    public decimal CompletionCost { get; init; }

    /// <summary>Provider-reported total, when available independently of the token cost breakdown.</summary>
    public decimal? ReportedTotalCost { get; init; }

    /// <summary>Returns the monetary total for compatible currencies.</summary>
    /// <exception cref="InvalidOperationException">Currencies cannot be combined.</exception>
    public decimal TotalCost => MonetaryTotal
        ?? throw new InvalidOperationException("Cost contains incompatible currencies.");

    public string Currency { get; init; }
        = "USD";
}
