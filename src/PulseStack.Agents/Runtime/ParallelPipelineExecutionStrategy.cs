using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Runtime.Context;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Agents.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;

namespace PulseStack.Agents.Runtime;

internal sealed class ParallelPipelineExecutionStrategy
    : IPipelineExecutionStrategy
{
    private readonly IAgentExecutionRuntime _agentRuntime;

    internal ParallelPipelineExecutionStrategy(
        IAgentExecutionRuntime agentRuntime)
    {
        _agentRuntime = agentRuntime ?? throw new ArgumentNullException(nameof(agentRuntime));
    }

    public async Task<PipelineExecutionState> ExecuteAsync(
        string pipelineName,
        IReadOnlyList<IAgent> agents,
        PipelineContext context,
        AgentExecutionContext executionContext,
        PipelineExecutionPolicy policy,
        CancellationToken cancellationToken = default)
    {
        var baseStepCount =
            context.Steps.Count;

        var baseToolResultCount =
            context.ToolResults.Count;

        var tasks = agents
            .Select((agent, index) => RunBranchAsync(
                agent,
                index,
                executionContext,
                baseStepCount,
                baseToolResultCount,
                _agentRuntime,
                policy,
                cancellationToken))
            .ToArray();

        var results =
            await Task.WhenAll(tasks);

        var errors =
            new List<PipelineExecutionError>();

        var usages =
            new List<AIUsage?>();
        var costs = new List<AICost?>();

        foreach (var result in results.OrderBy(r => r.Index))
        {
            foreach (var step in result.Steps)
            {
                context.Steps.Add(step);
            }

            foreach (var toolResult in result.ToolResults)
            {
                context.ToolResults.Add(toolResult);
            }

            usages.Add(result.Usage);
            costs.Add(result.Cost);

            if (result.Error is not null)
            {
                context.Items[
                    PipelineContextKeys.AgentError(
                        result.Agent.Name)] =
                            result.Error.Message;

                errors.Add(
                    new PipelineExecutionError
                    {
                        Code = "parallel_agent_execution_failed",

                        Message = result.Error.Message,

                        AgentName = result.Agent.Name,

                        Exception = result.Error
                    });

                continue;
            }

            context.Items[
                PipelineContextKeys.AgentOutput(
                    result.Agent.Name)] =
                        result.Output;

        }

        var outputs = results
            .OrderBy(r => r.Index)
            .Where(r => r.Error is null)
            .Select(r => r.Output)
            .ToArray();

        context.CurrentOutput =
            string.Join(
                Environment.NewLine,
                outputs);

        return new PipelineExecutionState
        {
            FinalOutput =
                context.CurrentOutput
                ?? string.Empty,

            Steps =
                context.Steps.ToList(),

            Errors =
                errors,

            TotalCost = CostAggregator.Aggregate(costs),

            TotalUsage =
                new UsageAggregator()
                    .Aggregate(usages)
        };
    }

    private static async Task<BranchResult> RunBranchAsync(
        IAgent agent,
        int index,
        AgentExecutionContext executionContext,
        int baseStepCount,
        int baseToolResultCount,
        IAgentExecutionRuntime agentRuntime,
        PipelineExecutionPolicy policy,
        CancellationToken cancellationToken)
    {
        var branch = executionContext.CreateBranch();

        branch.PipelineContext.Items[
            PipelineContextKeys.RuntimeExecutionId] =
                branch.ExecutionId;

        branch.PipelineContext.Items[
            PipelineContextKeys.RuntimeBranchId] =
                branch.BranchId;

        branch.PipelineContext.Items[
            PipelineContextKeys.RuntimeEventDispatcher] =
                branch.EventDispatcher;

        var input =
            branch.PipelineContext.CurrentOutput;

        var result =
            await agentRuntime.ExecuteAsync(
                agent,
                branch.PipelineContext,
                branch,
                policy,
                cancellationToken);

        executionContext.CompletedAgents.Enqueue(result);

        branch.PipelineContext.Steps.Add(
            new PipelineStepResult(
                agent.Name,
                result.Model,
                input,
                result.Success ? result.Output : null,
                result.Success,
                result.StartedAt,
                result.CompletedAt,
                result.RetryCount));

        if (result.Success)
        {
            return BranchResult.Success(
                index,
                agent,
                result.Output,
                result.Usage,
                result.Cost,
                branch.PipelineContext.Steps
                    .Skip(baseStepCount)
                    .ToList(),
                branch.PipelineContext.ToolResults
                    .Skip(baseToolResultCount)
                    .ToList());
        }

        var exception =
            result.Exception
            ?? new InvalidOperationException(
                "Agent execution failed.");

        return BranchResult.Failure(
            index,
            agent,
            result.Usage,
            result.Cost,
            branch.PipelineContext.Steps
                .Skip(baseStepCount)
                .ToList(),
            branch.PipelineContext.ToolResults
                .Skip(baseToolResultCount)
                .ToList(),
            exception);
    }

    private sealed record BranchResult(
        int Index,
        IAgent Agent,
        string Output,
        IReadOnlyList<PipelineStepResult> Steps,
        IReadOnlyList<ToolExecutionRecord> ToolResults,
        Exception? Error)
    {
        public AIUsage? Usage { get; init; }
        public AICost? Cost { get; init; }

        public static BranchResult Success(
            int index,
            IAgent agent,
            string output,
            AIUsage? usage,
            AICost? cost,
            IReadOnlyList<PipelineStepResult> steps,
            IReadOnlyList<ToolExecutionRecord> toolResults)
            => new(
                index,
                agent,
                output,
                steps,
                toolResults,
                null)
            {
                Cost = cost,
                Usage = usage
            };

        public static BranchResult Failure(
            int index,
            IAgent agent,
            AIUsage? usage,
            AICost? cost,
            IReadOnlyList<PipelineStepResult> steps,
            IReadOnlyList<ToolExecutionRecord> toolResults,
            Exception error)
            => new(
                index,
                agent,
                string.Empty,
                steps,
                toolResults,
                error)
            {
                Usage = usage,
                Cost = cost
            };
    }
}

               
