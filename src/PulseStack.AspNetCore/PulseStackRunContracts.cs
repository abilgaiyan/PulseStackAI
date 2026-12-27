using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.AspNetCore;

/// <summary>The body of <c>POST</c> to a mapped application.</summary>
/// <param name="Input">The text to run the application with.</param>
public sealed record PulseStackRunRequest(string? Input);

/// <summary>The body returned for a completed run.</summary>
/// <param name="Success">True when every step succeeded. A failed step is a result, not an HTTP error.</param>
/// <param name="Output">The final output text. Empty when the run failed.</param>
/// <param name="Error">A description of what failed, or null.</param>
/// <param name="Usage">Token usage, when the provider reported it.</param>
/// <param name="Cost">Estimated cost, when it could be computed.</param>
/// <param name="DurationMs">Wall-clock duration of the run in milliseconds, when measured.</param>
public sealed record PulseStackRunResponse(
    bool Success,
    string Output,
    string? Error,
    AIUsage? Usage,
    AICost? Cost,
    double? DurationMs);
