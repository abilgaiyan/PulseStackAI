namespace PulseStack.Abstractions.Runtime.Usage;

public sealed class AIUsage
{
    public string Provider { get; init; }
        = string.Empty;

    public string Model { get; init; }
        = string.Empty;

    public long PromptTokens { get; init; }

    public long CompletionTokens { get; init; }

    /// <summary>True when some usage is unavailable or only partially reported.</summary>
    public bool IsPartial { get; init; }

    /// <summary>Reported or aggregated total when distinct from the token breakdown.</summary>
    public long? ReportedTotalTokens { get; init; }

    public long TotalTokens => ReportedTotalTokens ?? (PromptTokens + CompletionTokens);
}
