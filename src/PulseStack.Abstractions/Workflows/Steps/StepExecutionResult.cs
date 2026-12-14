using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Abstractions.Workflows.Steps; 
public sealed class StepExecutionResult
{
    public string StepName { get; init; } = string.Empty;

    public bool Success { get; init; }

    public string? Output { get; init; }

    /// <summary>Elapsed execution time, when measured by the runtime.</summary>
    public TimeSpan? Duration { get; init; }

    public AIUsage? Usage { get; init; }

    /// <summary>Known execution cost, when available.</summary>
    public AICost? Cost { get; init; }

    /// <summary>True when no child execution occurred; excluded from cost aggregation.</summary>
    public bool IsSkipped { get; init; }

    /// <summary>Terminal failures in execution order; empty for successful steps.</summary>
    public IReadOnlyList<StepFailure> Failures { get; init; } = Array.Empty<StepFailure>();

    public StepFailure? Failure => Failures.FirstOrDefault();
}