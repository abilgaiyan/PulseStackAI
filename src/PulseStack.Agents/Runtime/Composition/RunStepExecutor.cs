using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

internal sealed class RunStepExecutor
    : IStepExecutor
{
    private readonly IAgentExecutionRuntime _agentRuntime;

    public RunStepExecutor(
        IAgentExecutionRuntime agentRuntime)
    {
        _agentRuntime = agentRuntime;
    }

    public bool CanExecute(
        IWorkflowStep step)
        => step is RunStep;

    public async Task<StepExecutionResult> ExecuteAsync(
        IWorkflowStep step,
        PipelineContext context,
        CancellationToken cancellationToken = default)
    {
        var runStep = (RunStep)step;
        var agent = runStep.Agent;

        var executionContext =
            new AgentExecutionContext(
                context,
                [],
                cancellationToken);

        var result =
            await _agentRuntime.ExecuteAsync(
                agent,
                context,
                executionContext,
                new PipelineExecutionPolicy(),
                cancellationToken);

        var (failureCode, failureMessage) = result.Success
            ? (string.Empty, string.Empty)
            : StepFailureClassifier.Classify(result.Exception);

        return new StepExecutionResult
        {
            StepName = agent.Name,
            Success = result.Success,
            Output = result.Output,
            Usage = result.Usage,
            Cost = result.Cost,
            Failures = result.Success ? [] : Array.AsReadOnly(new[]
            {
                new StepFailure(runStep.Id, runStep.Name, failureCode, failureMessage)
            })
        };
    }
}
