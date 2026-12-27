using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.AspNetCore;

/// <summary>Maps workflow progress events to the names and JSON payloads sent over server-sent events.</summary>
internal static class PulseStackStreamEvents
{
    internal const string ErrorEvent = "error";

    internal static (string EventType, Dictionary<string, object?> Data) Map(WorkflowProgressEvent progress)
    {
        switch (progress)
        {
            case WorkflowStartedProgress started:
                return ("workflow-started", new()
                {
                    ["timestamp"] = started.Timestamp,
                    ["workflow"] = started.WorkflowName,
                    ["stepCount"] = started.StepCount
                });

            case StepStartedProgress stepStarted:
                return ("step-started", new()
                {
                    ["timestamp"] = stepStarted.Timestamp,
                    ["step"] = stepStarted.StepName,
                    ["stepKind"] = stepStarted.StepKind,
                    ["parent"] = stepStarted.ParentStepName
                });

            case StepCompletedProgress stepCompleted:
                return ("step-completed", new()
                {
                    ["timestamp"] = stepCompleted.Timestamp,
                    ["step"] = stepCompleted.StepName,
                    ["stepKind"] = stepCompleted.StepKind,
                    ["parent"] = stepCompleted.ParentStepName,
                    ["success"] = stepCompleted.Result.Success,
                    ["durationMs"] = stepCompleted.Result.Duration?.TotalMilliseconds,
                    ["error"] = Describe(stepCompleted.Result.Failures)
                });

            case TextDeltaProgress delta:
                return ("text-delta", new()
                {
                    ["timestamp"] = delta.Timestamp,
                    ["step"] = delta.StepName,
                    ["parent"] = delta.ParentStepName,
                    ["attempt"] = delta.Attempt,
                    ["turn"] = delta.TurnIndex,
                    ["text"] = delta.Text
                });

            case ModelTurnCompletedProgress turn:
                return ("model-turn-completed", new()
                {
                    ["timestamp"] = turn.Timestamp,
                    ["step"] = turn.StepName,
                    ["parent"] = turn.ParentStepName,
                    ["attempt"] = turn.Attempt,
                    ["turn"] = turn.TurnIndex,
                    ["toolCalls"] = turn.ToolCallCount
                });

            case AttemptDiscardedProgress discarded:
                return ("attempt-discarded", new()
                {
                    ["timestamp"] = discarded.Timestamp,
                    ["step"] = discarded.StepName,
                    ["parent"] = discarded.ParentStepName,
                    ["attempt"] = discarded.Attempt,
                    ["reason"] = discarded.Reason
                });

            case WorkflowCompletedProgress completed:
                return ("completed", new()
                {
                    ["timestamp"] = completed.Timestamp,
                    ["success"] = completed.Result.Success,
                    ["output"] = completed.Result.FinalOutput,
                    ["error"] = completed.Result.Success ? null : Describe(completed.Result.Steps.SelectMany(s => s.Failures)),
                    ["usage"] = completed.Result.Usage,
                    ["cost"] = completed.Result.Cost,
                    ["durationMs"] = completed.Result.Duration?.TotalMilliseconds
                });

            default:
                // A progress type added later is still delivered, under its type name.
                return (progress.GetType().Name, new() { ["timestamp"] = progress.Timestamp });
        }
    }

    private static string? Describe(IEnumerable<PulseStack.Abstractions.Workflows.Steps.StepFailure> failures)
    {
        var lines = failures.Select(f => $"{f.StepName}: {f.Code} - {f.Message}").ToArray();
        return lines.Length == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
