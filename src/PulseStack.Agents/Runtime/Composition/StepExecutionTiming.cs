using System.Diagnostics;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

internal static class StepExecutionTiming
{
    internal static async Task<StepExecutionResult> ExecuteAsync(
        IStepExecutor executor,
        IWorkflowStep step,
        PipelineContext context,
        CancellationToken cancellationToken = default,
        bool recordOutput = true)
    {
        var started = Stopwatch.GetTimestamp();
        var stepKind = step.GetType().Name;
        var parent = WorkflowProgressSink.CurrentParent;

        if (WorkflowProgressSink.IsActive)
        {
            await WorkflowProgressSink.PublishAsync(
                    new StepStartedProgress(DateTimeOffset.UtcNow, step.Name, stepKind, parent),
                    cancellationToken)
                .ConfigureAwait(false);
            WorkflowProgressSink.EnterStep(step.Name);
        }

        var result = await executor.ExecuteAsync(step, context, cancellationToken);

        var timed = new StepExecutionResult
        {
            StepName = result.StepName,
            Success = result.Success,
            Output = result.Output,
            Usage = result.Usage,
            Cost = result.Cost,
            IsSkipped = result.IsSkipped,
            Failures = result.Failures,
            Duration = Stopwatch.GetElapsedTime(started)
        };

        // Parallel branches share one context and run concurrently, so the parallel
        // executor records their outputs itself after all branches have finished.
        if (recordOutput)
            StepOutputRecorder.Record(context, timed);

        if (WorkflowProgressSink.IsActive)
        {
            await WorkflowProgressSink.PublishAsync(
                    new StepCompletedProgress(DateTimeOffset.UtcNow, step.Name, stepKind, parent, timed),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return timed;
    }
}
