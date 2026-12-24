using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

/// <summary>
/// Maps a runtime exception to a stable failure code and a safe message.
/// The exception message itself is never copied, because it may contain secrets.
/// </summary>
internal static class StepFailureClassifier
{
    public static (string Code, string Message) Classify(Exception? exception)
    {
        var current = exception;
        while (current is not null)
        {
            switch (current)
            {
                case TimeoutException:
                    return (StepFailureCodes.Timeout,
                        "Agent execution timed out. Increase the timeout or check provider latency.");
                case HttpRequestException:
                    return (StepFailureCodes.Provider,
                        "The model provider could not be reached or returned an error. Check the endpoint, API key and model name.");
            }

            current = current.InnerException;
        }

        return (StepFailureCodes.AgentExecutionFailed,
            "Agent execution failed. Check runtime diagnostics for the cause.");
    }
}
