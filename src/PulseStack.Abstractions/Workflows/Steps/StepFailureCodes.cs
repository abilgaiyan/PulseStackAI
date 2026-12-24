namespace PulseStack.Abstractions.Workflows.Steps;

/// <summary>
/// Stable, safe codes carried by <see cref="StepFailure.Code"/>.
/// Codes never contain exception messages, which may include secrets.
/// </summary>
public static class StepFailureCodes
{
    /// <summary>The step failed for a reason that could not be classified.</summary>
    public const string AgentExecutionFailed = "AgentExecutionFailed";

    /// <summary>The step exceeded a time limit (for example a model call timed out).</summary>
    public const string Timeout = "Timeout";

    /// <summary>The model provider could not be reached or returned an error response.</summary>
    public const string Provider = "Provider";
}
