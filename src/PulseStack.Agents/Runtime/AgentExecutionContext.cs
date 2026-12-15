using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Agents;
using PulseStack.Agents.Runtime.Context;
using PulseStack.Agents.Runtime.Diagnostics;

namespace PulseStack.Agents.Runtime;

internal sealed class AgentExecutionContext
{
    public AgentExecutionContext(
        PipelineContext pipelineContext,
        IList<ChatMessage> messages,
        CancellationToken cancellationToken,
        IAgent? agent = null,
        IServiceProvider? services = null,
        IPipelineContextCloner? pipelineContextCloner = null,
        Guid? executionId = null,
        Guid? branchId = null,
        DateTimeOffset? startedAt = null,
        IDictionary<string, object?>? metadata = null,
        IRuntimeEventDispatcher? eventDispatcher = null)
    {
        PipelineContext = pipelineContext ?? throw new ArgumentNullException(nameof(pipelineContext));
        Messages = messages ?? throw new ArgumentNullException(nameof(messages));
        CancellationToken = cancellationToken;
        Agent = agent;
        Services = services;
        PipelineContextCloner = pipelineContextCloner ?? new PipelineContextCloner();
        ExecutionId = executionId ?? Guid.NewGuid();
        BranchId = branchId;
        StartedAt = startedAt ?? DateTimeOffset.UtcNow;
        Metadata = metadata is null
            ? new Dictionary<string, object?>()
            : new Dictionary<string, object?>(metadata);
        EventDispatcher = eventDispatcher ?? new RuntimeEventDispatcher();
    }

    internal System.Collections.Concurrent.ConcurrentQueue<AgentExecutionResult> CompletedAgents { get; } = new();

    internal List<AIUsage?> ReportedUsage { get; } = new();
    internal List<AICost?> ReportedCosts { get; } = new();

    public IAgent? Agent { get; }

    public Guid ExecutionId { get; }

    public Guid? BranchId { get; }

    public DateTimeOffset StartedAt { get; }

    public IDictionary<string, object?> Metadata { get; }

    public IRuntimeEventDispatcher EventDispatcher { get; }

    public PipelineContext PipelineContext { get; }

    public CancellationToken CancellationToken { get; }

    public IList<ChatMessage> Messages { get; }

    public IList<ChatMessage> ToolExecutionResults { get; } = new List<ChatMessage>();

    public IServiceProvider? Services { get; }

    private IPipelineContextCloner PipelineContextCloner { get; }

    internal AgentExecutionContext CreateAttempt(PipelineContext context, IAgent agent, CancellationToken cancellationToken)
        => new(context, new List<ChatMessage>(Messages), cancellationToken, agent,
            Services, PipelineContextCloner, ExecutionId, BranchId, StartedAt,
            Metadata, EventDispatcher);

    public AgentExecutionContext CreateBranch()
    {
        var clonedContext = PipelineContextCloner.Clone(PipelineContext);

        return new AgentExecutionContext(
            clonedContext,
            new List<ChatMessage>(Messages),
            CancellationToken,
            Agent,
            Services,
            PipelineContextCloner,
            ExecutionId,
            Guid.NewGuid(),
            metadata: Metadata,
            eventDispatcher: EventDispatcher);
    }
}
