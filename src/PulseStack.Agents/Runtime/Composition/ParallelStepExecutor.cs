using PulseStack.Agents.Runtime.Costing;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Agents.Runtime.Usage;


namespace PulseStack.Agents.Runtime.Composition;
internal sealed class ParallelStepExecutor
    : CompositeStepExecutor
{
    public ParallelStepExecutor(
        IStepExecutorResolver resolver)
        : base(resolver)
    {
    }

    public override bool CanExecute(
        IWorkflowStep step)
        => step is ParallelStep;

    public override async Task<StepExecutionResult> ExecuteAsync(
        IWorkflowStep step,
        PipelineContext context,
        CancellationToken cancellationToken = default)
    {
        var ParallelStep =
            (ParallelStep)step;

        var tasks =
            ParallelStep.Steps
                .Select(async child =>
                {
                    StepOutputRecorder.EnterParallelBranch();

                    return await ExecuteStepAsync(
                        child,
                        context,
                        cancellationToken,
                        recordOutput: false);
                });

        var results =
            await Task.WhenAll(tasks);

        // Branches ran concurrently on a shared context; record their outputs now,
        // sequentially and in authored order.
        foreach (var branchResult in results)
            StepOutputRecorder.Record(context, branchResult);

        var output =
            ParallelStep.LabelOutputs
                ? string.Join(
                    Environment.NewLine + Environment.NewLine,
                    results
                        .Where(x => !string.IsNullOrWhiteSpace(x.Output))
                        .Select(x => $"## {x.StepName}{Environment.NewLine}{x.Output}"))
                : string.Join(
                    Environment.NewLine,
                    results
                        .Select(x => x.Output)
                        .Where(x => !string.IsNullOrWhiteSpace(x)));

        context.CurrentOutput = output;

        return new StepExecutionResult
        {
            StepName = ParallelStep.Name,
            Success = results.All(x => x.Success),
            Output = output,
            Failures = Array.AsReadOnly(results.SelectMany(x => x.Failures).ToArray()),
            Cost = CostAggregator.Aggregate(results.Where(x => !x.IsSkipped).Select(x => x.Cost)),
            IsSkipped = results.All(x => x.IsSkipped),
            Usage =
                results.Any(x => !x.IsSkipped && x.Usage is not null)
                    ? new UsageAggregator()
                        .Aggregate(
                            results.Where(x => !x.IsSkipped).Select(x => x.Usage))
                    : null
        };
    }
}
