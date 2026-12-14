using PulseStack.Agents.Runtime.Costing;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

internal sealed class RetryStepExecutor
    : CompositeStepExecutor
{
    public RetryStepExecutor(
        IStepExecutorResolver resolver)
        : base(resolver)
    {
    }

    public override bool CanExecute(
        IWorkflowStep step)
        => step is RetryStep;

    public override async Task<StepExecutionResult> ExecuteAsync(
        IWorkflowStep step,
        PipelineContext context,
        CancellationToken cancellationToken = default)
    {
        var retryStep =
            (RetryStep)step;

        StepExecutionResult? lastResult = null;
        var usages = new List<AIUsage?>();
        var costs = new List<AICost?>();

        for (var attempt = 1;
            attempt <= retryStep.MaxAttempts;
            attempt++)
        {
            lastResult =
                await ExecuteStepAsync(
                    retryStep.Step,
                    context,
                    cancellationToken);

            if (!lastResult.IsSkipped)
                usages.Add(lastResult.Usage);
            if (!lastResult.IsSkipped)
                costs.Add(lastResult.Cost);

            if (lastResult.Success)
            {
                return new StepExecutionResult
                {
                    StepName = retryStep.Name,
                    Success = lastResult.Success,
                    Output = lastResult.Output,
                    Cost = CostAggregator.Aggregate(costs),
                    IsSkipped = costs.Count == 0,
                    Usage = usages.Any(x => x is not null) ? new UsageAggregator().Aggregate(usages) : null,
                    Failures = lastResult.Failures
                };
            }
        }

        return new StepExecutionResult
        {
            StepName = retryStep.Name,
            Success = lastResult!.Success,
            Output = lastResult.Output,
            Cost = CostAggregator.Aggregate(costs),
            IsSkipped = costs.Count == 0,
            Usage = usages.Any(x => x is not null) ? new UsageAggregator().Aggregate(usages) : null,
            Failures = lastResult.Failures
        };
    }        
    
}
