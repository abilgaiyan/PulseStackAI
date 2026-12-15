namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class AICost
{
    /// <summary>True when the estimate covers only part of the execution.</summary>
    public bool IsPartial { get; init; }

    /// <summary>True when contributions cannot be combined into one currency.</summary>
    public bool HasCurrencyConflict { get; init; }

    /// <summary>The monetary total, or null when currencies cannot be combined or the total exceeds decimal capacity.</summary>
    public decimal? MonetaryTotal
    {
        get
        {
            if (HasCurrencyConflict || HasArithmeticOverflow)
                return null;

            try
            {
                return ReportedTotalCost ?? (PromptCost + CompletionCost);
            }
            catch (OverflowException)
            {
                return null;
            }
        }
    }

    /// <summary>True when aggregated monetary amounts exceed decimal capacity.</summary>
    public bool HasArithmeticOverflow { get; init; }

    public AICostSource Source { get; init; }

    public decimal PromptCost { get; init; }

    public decimal CompletionCost { get; init; }

    /// <summary>Provider-reported total, when available independently of the token cost breakdown.</summary>
    public decimal? ReportedTotalCost { get; init; }

    /// <summary>Returns the monetary total, or null for incompatible currencies or arithmetic overflow.</summary>
    public decimal? TotalCost => MonetaryTotal;

    public string Currency { get; init; }
        = "USD";
}
