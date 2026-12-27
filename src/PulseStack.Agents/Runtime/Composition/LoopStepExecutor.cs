using PulseStack.Agents.Runtime.Costing;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

internal sealed class LoopStepExecutor
    : CompositeStepExecutor
{
    public LoopStepExecutor(
        IStepExecutorResolver resolver)
        : base(resolver)
    {
    }

    public override bool CanExecute(
        IWorkflowStep step)
        => step is LoopStep;

    public override async Task<StepExecutionResult> ExecuteAsync(
        IWorkflowStep step,
        PipelineContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(context);

        var loopStep = (LoopStep)step;

        StepExecutionResult? lastResult = null;
        var outputs = new List<string>();
        var usages = new List<AIUsage?>();
        var costs = new List<AICost?>();

        foreach (var item in loopStep.Items(context))
        {
            context.Items["CurrentItem"] = item;
            if (loopStep.FanOutText)
                context.CurrentOutput = item?.ToString() ?? string.Empty;

            lastResult =
                await ExecuteStepAsync(
                    loopStep.Step,
                    context,
                    cancellationToken);

            if (loopStep.FanOutText && lastResult.Success)
                outputs.Add(lastResult.Output ?? string.Empty);

            if (!lastResult.IsSkipped)
                usages.Add(lastResult.Usage);
            if (!lastResult.IsSkipped)
                costs.Add(lastResult.Cost);

            if (!lastResult.Success)
            {
                return new StepExecutionResult
                {
                    StepName = loopStep.Name,
                    Success = lastResult.Success,
                    Output = lastResult.Output,
                    Cost = CostAggregator.Aggregate(costs),
                    IsSkipped = costs.Count == 0,
                    Usage = usages.Any(x => x is not null) ? new UsageAggregator().Aggregate(usages) : null,
                    Failures = lastResult.Failures
                };
            }
        }

        string? joined = null;
        if (loopStep.FanOutText && outputs.Count > 0)
        {
            joined = string.Join(Environment.NewLine, outputs);
            context.CurrentOutput = joined;
        }

        return new StepExecutionResult
        {
            StepName = loopStep.Name,
            Success = lastResult?.Success ?? true,
            Output = joined ?? lastResult?.Output ?? context.CurrentOutput,
            Cost = CostAggregator.Aggregate(costs),
            IsSkipped = costs.Count == 0,
            Usage = usages.Any(x => x is not null) ? new UsageAggregator().Aggregate(usages) : null
        };
    }
}
