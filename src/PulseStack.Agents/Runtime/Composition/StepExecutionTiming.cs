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
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var result = await executor.ExecuteAsync(step, context, cancellationToken);

        return new StepExecutionResult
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
    }
}
