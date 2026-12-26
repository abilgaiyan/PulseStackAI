using System.Text;
using PulseStack.Agents.Runtime.Composition;
using PulseStack.Agents.Runtime.Costing;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Memory;
using PulseStack.Abstractions.Knowledge;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Tools;
using PulseStack.Agents.Runtime.Context;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Agents.Runtime.Diagnostics.Events;
using PulseStack.Agents.Runtime.Tools;
using PulseStack.Agents.Runtime.Usage;
using RuntimeToolExecutor = PulseStack.Agents.Runtime.Tools.ToolExecutor;

namespace PulseStack.Agents.Runtime;

public sealed class AgentRuntime : IAgentRuntime, IAgentExecutionRuntime
{
    private readonly ExecutionCostResolver _costResolver = new(new UnconfiguredModelPricingProvider(), new CostCalculator());
    private const int MaxToolIterations = 3;
    private readonly IReadOnlyCollection<IKnowledgeSource> _knowledge = [];
    private readonly int _knowledgeLimit = 64 * 1024;

    private readonly IChatClient? _client;
    private readonly IChatClientFactory? _clientFactory;
    private readonly ToolExecutionLoop? _toolExecutionLoop;
    private readonly string? _instructions;
    private readonly float? _temperature;
    private readonly int? _maxOutputTokens;
    private readonly IToolRegistry? _tools;
    private readonly IConversationMemory? _memory;
    private readonly string? _model;
    private readonly string? _provider;
    private readonly IReportedCostExtractor[] _reportedCostExtractors = [];
    private readonly IAgent? _agent;
    private readonly IRuntimeEventDispatcher _eventDispatcher;
    private readonly UsageExtractorRegistry _usageExtractors;

    internal AgentRuntime(
        IRuntimeEventDispatcher eventDispatcher,
        ExecutionCostResolver? costResolver = null)
    {
        _costResolver = costResolver ?? _costResolver;
        _eventDispatcher = eventDispatcher ?? throw new ArgumentNullException(nameof(eventDispatcher));
        _usageExtractors = UsageExtractorRegistry.CreateDefault();
    }

    public AgentRuntime(
        IChatClient client,
        IToolExecutor toolExecutor,
        string? instructions,
        float? temperature,
        IToolRegistry? tools,
        IConversationMemory? memory = null,
        string? model = null,
        IAgent? agent = null)
        : this(
            client,
            toolExecutor,
            instructions,
            temperature,
            tools,
            memory,
            model,
            agent,
            new RuntimeEventDispatcher())
    {
    }

    internal AgentRuntime(
        IChatClient client,
        IToolExecutor toolExecutor,
        string? instructions,
        float? temperature,
        IToolRegistry? tools,
        IConversationMemory? memory,
        string? model,
        IAgent? agent,
        IRuntimeEventDispatcher eventDispatcher,
        UsageExtractorRegistry? usageExtractors = null,
        IReadOnlyCollection<IKnowledgeSource>? knowledge = null,
        KnowledgeExecutionOptions? knowledgeOptions = null,
        ExecutionCostResolver? costResolver = null,
        string? provider = null,
        IEnumerable<IReportedCostExtractor>? reportedCostExtractors = null,
        int? maxOutputTokens = null)
    {
        _reportedCostExtractors = reportedCostExtractors?.ToArray() ?? [];
        _maxOutputTokens = maxOutputTokens;
        _provider = provider;
        _costResolver = costResolver ?? _costResolver;
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _knowledge = knowledge?.ToArray() ?? [];
        _knowledgeLimit = KnowledgeContribution.SnapshotLimit(knowledgeOptions);
        _instructions = instructions;
        _temperature = temperature;
        _tools = tools;
        _memory = memory;
        _model = model;
        _agent = agent;
        _eventDispatcher = eventDispatcher ?? throw new ArgumentNullException(nameof(eventDispatcher));
        _usageExtractors =
            usageExtractors
            ?? UsageExtractorRegistry.CreateDefault();
        _toolExecutionLoop = new ToolExecutionLoop(
            tools,
            new RuntimeToolExecutor(toolExecutor));
    }

    public AgentRuntime(
        IChatClientFactory clientFactory,
        IToolExecutor toolExecutor,
        string model,
        string? instructions,
        float? temperature,
        IToolRegistry? tools,
        IConversationMemory? memory = null,
        IAgent? agent = null)
        : this(
            clientFactory,
            toolExecutor,
            model,
            instructions,
            temperature,
            tools,
            memory,
            agent,
            new RuntimeEventDispatcher())
    {
    }

    internal AgentRuntime(
        IChatClientFactory clientFactory,
        IToolExecutor toolExecutor,
        string model,
        string? instructions,
        float? temperature,
        IToolRegistry? tools,
        IConversationMemory? memory,
        IAgent? agent,
        IRuntimeEventDispatcher eventDispatcher,
        UsageExtractorRegistry? usageExtractors = null,
        IReadOnlyCollection<IKnowledgeSource>? knowledge = null,
        KnowledgeExecutionOptions? knowledgeOptions = null,
        ExecutionCostResolver? costResolver = null)
    {
        _costResolver = costResolver ?? _costResolver;
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _model = string.IsNullOrWhiteSpace(model)
            ? throw new ArgumentException("Model is required.", nameof(model))
            : model;
        _knowledge = knowledge?.ToArray() ?? [];
        _knowledgeLimit = KnowledgeContribution.SnapshotLimit(knowledgeOptions);
        _instructions = instructions;
        _temperature = temperature;
        _tools = tools;
        _memory = memory;
        _agent = agent;
        _eventDispatcher = eventDispatcher ?? throw new ArgumentNullException(nameof(eventDispatcher));
        _usageExtractors =
            usageExtractors
            ?? UsageExtractorRegistry.CreateDefault();
        _toolExecutionLoop = new ToolExecutionLoop(
            tools,
            new RuntimeToolExecutor(toolExecutor));
    }

    public async Task<AgentResponse> RunAsync(
        PipelineContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (IsAgentLifecycleManaged(context))
        {
            var managedEventDispatcher =
                ResolveEventDispatcher(context);

            var managedExecutionContext = new AgentExecutionContext(
                context,
                new List<ChatMessage>(),
                cancellationToken,
                _agent,
                executionId: ResolveExecutionId(context),
                branchId: ResolveBranchId(context),
                metadata: SnapshotPipelineMetadata(context.Items),
                eventDispatcher: managedEventDispatcher);

                return await RunCoreAsync(
                    context,
                    managedExecutionContext,
                    cancellationToken);

        }

        var messages = await BuildMessagesAsync(
            context,
            context.CurrentOutput,
            cancellationToken);

        var eventDispatcher =
            ResolveEventDispatcher(context);

        var executionContext = new AgentExecutionContext(
            context,
            messages,
            cancellationToken,
            _agent,
            executionId: ResolveExecutionId(context),
            branchId: ResolveBranchId(context),
            metadata: SnapshotPipelineMetadata(context.Items),
            eventDispatcher: eventDispatcher);

        var options = BuildChatOptions();
        var startedAt = DateTimeOffset.UtcNow;

        executionContext.EventDispatcher.Dispatch(
            new AgentStartedEvent(
                executionContext.ExecutionId,
                startedAt,
                _agent?.Name,
                _model,
                executionContext.BranchId,
                SnapshotMetadata(executionContext.Metadata)));

        try
        {
            var response = await ExecuteToolLoopAsync(
                executionContext,
                options);
            var completedAt = DateTimeOffset.UtcNow; 
           
            executionContext.EventDispatcher.Dispatch(
                new AgentCompletedEvent(
                    executionContext.ExecutionId,
                    startedAt,
                    _agent?.Name,
                    _model,
                    executionContext.BranchId,
                    true,
                    null,
                    completedAt - startedAt,
                    SnapshotMetadata(executionContext.Metadata)));

            return response;
        }
        catch (Exception ex)
        {
            var completedAt =
                DateTimeOffset.UtcNow;
            executionContext.EventDispatcher.Dispatch(
                new AgentCompletedEvent(
                    executionContext.ExecutionId,
                    startedAt,
                    _agent?.Name,
                    _model,
                    executionContext.BranchId,
                    false,
                    ex.Message,
                    completedAt - startedAt,
                    SnapshotMetadata(executionContext.Metadata)));

            throw;
        }
    }

    Task<AgentExecutionResult> IAgentExecutionRuntime.ExecuteAsync(
        IAgent agent,
        PipelineContext context,
        AgentExecutionContext executionContext,
        PipelineExecutionPolicy policy,
        CancellationToken cancellationToken)
        => ExecuteAsync(
            agent,
            context,
            executionContext,
            policy,
            cancellationToken);

    internal async Task<AgentExecutionResult> ExecuteAsync(
        IAgent agent,
        PipelineContext context,
        AgentExecutionContext executionContext,
        PipelineExecutionPolicy policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(executionContext);
        ArgumentNullException.ThrowIfNull(policy);

        var startedAt =
            DateTimeOffset.UtcNow;

        var retryCount = 0;


        executionContext.EventDispatcher.Dispatch(
            new AgentStartedEvent(
                executionContext.ExecutionId,
                startedAt,
                agent.Name,
                AgentRuntimeMetadata.ResolveModel(agent),
                executionContext.BranchId,
                SnapshotPipelineMetadata(context.Items)));

        var attemptUsages = new List<AIUsage?>();
        var attemptCosts = new List<AICost?>();
        var model = "";

        while (true)
        {
            var attemptContext = executionContext.CreateAttempt(context, agent, cancellationToken);
            var responseAccounted = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var response =
                    await ExecuteAgentAsync(
                        agent,  
                        context,
                        attemptContext,
                        cancellationToken);

                var output =
                    response.Text ?? string.Empty;

                context.CurrentOutput =
                    output;

                model =
                    response.Model
                    ?? AgentRuntimeMetadata.ResolveModel(agent);

                attemptUsages.Add(response.Usage);
                attemptCosts.Add(attemptContext.ReportedCosts.Count > 0
                    ? response.Cost
                    : _costResolver.Resolve(response.Usage, response.Cost));
                responseAccounted = true;

                var completedAt =
                    DateTimeOffset.UtcNow;

                executionContext.EventDispatcher.Dispatch(
                    new AgentCompletedEvent(
                        executionContext.ExecutionId,
                        completedAt,
                        agent.Name,
                        AgentRuntimeMetadata.ResolveModel(agent),
                        executionContext.BranchId,
                        true,
                        null,
                        completedAt - startedAt,
                        SnapshotPipelineMetadata(context.Items)));

                return new AgentExecutionResult
                {
                    Success = true,
                    Output = output,
                    Model = model,
                    RetryCount = retryCount,
                    Usage = AggregateReportedUsage(attemptUsages),
                    Cost = CostAggregator.Aggregate(attemptCosts),
                    StartedAt = startedAt,
                    CompletedAt = completedAt
                };
            }
            catch (OperationCanceledException ex)
                when (cancellationToken.IsCancellationRequested)
            {
                var completedAt =
                    DateTimeOffset.UtcNow;

                executionContext.EventDispatcher.Dispatch(
                    new AgentCompletedEvent(
                        executionContext.ExecutionId,
                        completedAt,
                        agent.Name,
                        model,
                        executionContext.BranchId,
                        false,
                        ex.Message,
                        completedAt - startedAt,
                        SnapshotPipelineMetadata(context.Items)));

                throw;
            }
            catch (Exception ex)
            {
                if (!responseAccounted)
                {
                    attemptUsages.AddRange(attemptContext.ReportedUsage);
                    attemptCosts.AddRange(attemptContext.ReportedCosts);
                    attemptCosts.Add(null);
                    attemptUsages.Add(null);
                }
                if (retryCount < policy.MaxRetries)
                {
                    if (WorkflowProgressSink.IsActive)
                    {
                        await WorkflowProgressSink.PublishAsync(
                            new AttemptDiscardedProgress(
                                DateTimeOffset.UtcNow,
                                WorkflowProgressSink.CurrentStepName ?? agent.Name,
                                WorkflowProgressSink.CurrentStepParent,
                                retryCount,
                                ex.Message),
                            cancellationToken).ConfigureAwait(false);
                    }

                    retryCount++;
                    WorkflowProgressSink.SetAttempt(retryCount);

                    executionContext.EventDispatcher.Dispatch(
                        new AgentRetryEvent(
                            executionContext.ExecutionId,
                            DateTimeOffset.UtcNow,
                            agent.Name,
                            retryCount,
                            ex.Message));

                    continue;
                }

                var completedAt =
                    DateTimeOffset.UtcNow;

                executionContext.EventDispatcher.Dispatch(
                    new AgentCompletedEvent(
                        executionContext.ExecutionId,
                        completedAt,
                        agent.Name,
                        model,
                        executionContext.BranchId,
                        false,
                        ex.Message,
                        completedAt - startedAt,
                        SnapshotPipelineMetadata(context.Items)));

                return new AgentExecutionResult
                {
                    Success = false,
                    Output = context.CurrentOutput ?? string.Empty,
                    Model = model,
                    RetryCount = retryCount,
                    Exception = ex,
                    Usage = AggregateReportedUsage(attemptUsages),
                    Cost = CostAggregator.Aggregate(attemptCosts),
                    StartedAt = startedAt,
                    CompletedAt = completedAt
                };
            }
        }
    }

    internal async Task<AgentResponse> RunCoreAsync(
        PipelineContext context,
        AgentExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(executionContext);

        var messages = await BuildMessagesAsync(
            context,
            context.CurrentOutput,
            cancellationToken);

        var agentExecutionContext =
            new AgentExecutionContext(
                context,
                messages,
                cancellationToken,
                _agent,
                executionId: executionContext.ExecutionId,
                branchId: executionContext.BranchId,
                metadata: SnapshotPipelineMetadata(context.Items),
                eventDispatcher: executionContext.EventDispatcher);

        var options = BuildChatOptions();

        var response =
            await ExecuteToolLoopAsync(
                agentExecutionContext,
                options, executionContext.ReportedUsage, executionContext.ReportedCosts);

        return response;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string input,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken = default)
    {
        var messages = await BuildMessagesAsync(
            null,
            input,
            cancellationToken);

        var options = BuildChatOptions();

        var responseBuilder = new StringBuilder();

        cancellationToken.ThrowIfCancellationRequested();
        var client = ResolveClient();
        await foreach (var update in client.GetStreamingResponseAsync(
            messages,
            options,
            cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(update.Text))
                continue;

            responseBuilder.Append(update.Text);

            yield return update.Text;
        }

        PersistAssistantMessage(responseBuilder.ToString());
    }

    private async Task<List<ChatMessage>> BuildMessagesAsync(
        PipelineContext? context,
        string input,
        CancellationToken cancellationToken)
    {
        var contribution = await KnowledgeContribution.RetrieveAsync(
            _knowledge, input, _knowledgeLimit, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var messages = new List<ChatMessage>();

        AddSystemInstructions(messages);

        AddToolInstructions(messages);

        AddPipelineContext(context, messages);

        AddMemory(messages);

        if (contribution is not null)
            messages.Add(new ChatMessage(ChatRole.User, contribution));

        var userMessage = new ChatMessage(
            ChatRole.User,
            input);

        messages.Add(userMessage);

        _memory?.Add(userMessage);

        return messages;
    }

    private void AddSystemInstructions(
        List<ChatMessage> messages)
    {
        if (string.IsNullOrWhiteSpace(_instructions))
            return;

        messages.Add(new ChatMessage(
            ChatRole.System,
            _instructions));
    }

    private void AddToolInstructions(
        List<ChatMessage> messages)
    {
        if (_tools is null)
            return;

        var toolPrompt = ToolPromptBuilder.Build(
            _tools.GetAll()
                .Where(t => t.IsEnabled)
                .ToList());

        messages.Add(new ChatMessage(
            ChatRole.System,
            toolPrompt));
    }

    private void AddPipelineContext(
        PipelineContext? context,
        List<ChatMessage> messages)
    {
        if (context is null)
            return;

        if (context.ToolResults.Count == 0)
            return;

        var builder = new StringBuilder();

        builder.AppendLine("Previous tool execution results:");

        foreach (var tool in context.ToolResults)
        {
            builder.AppendLine($"Tool: {tool.ToolName}");

            builder.AppendLine($"Input: {tool.Input}");

            builder.AppendLine($"Result: {RuntimeToolExecutor.FormatResult(tool.Result)}");

            builder.AppendLine();
        }

        messages.Add(new ChatMessage(
            ChatRole.System,
            builder.ToString()));
    }

    private void AddMemory(
        List<ChatMessage> messages)
    {
        if (_memory is null)
            return;

        messages.AddRange(_memory.Messages);
    }

    private async Task<AgentResponse> ExecuteToolLoopAsync(
        AgentExecutionContext executionContext,
        ChatOptions options,
        List<AIUsage?>? reportedUsage = null,
        List<AICost?>? reportedCosts = null)
    {
        if (_toolExecutionLoop is null)
        {
            throw new InvalidOperationException(
                "This runtime instance is not configured for direct agent execution.");
        }

        var client = ResolveClient();
        var usages = reportedUsage ?? new List<AIUsage?>();
        var costs = reportedCosts ?? new List<AICost?>();
        for (int i = 0; i < MaxToolIterations; i++)
        {
            executionContext.CancellationToken.ThrowIfCancellationRequested();

            var response = await GetModelResponseAsync(client, executionContext, options, i);

            var agentResponse = ToAgentResponse(response);
            usages.Add(agentResponse.Usage);
            costs.Add(_costResolver.Resolve(agentResponse.Usage, agentResponse.Cost));
            var text = response.Text ?? string.Empty;

            var toolExecution = await _toolExecutionLoop.ExecuteAsync(
                text,
                executionContext);

            if (!toolExecution.HasToolCalls)
            {
                executionContext.PipelineContext.CurrentOutput = text;

                PersistAssistantMessage(text);

                return WithCumulativeUsage(agentResponse, usages, costs);
            }

            var assistantMessage = new ChatMessage(
                ChatRole.Assistant,
                text);

            executionContext.Messages.Add(assistantMessage);

            _memory?.Add(assistantMessage);

            foreach (var toolMessage in toolExecution.Messages)
            {
                executionContext.Messages.Add(toolMessage);

                _memory?.Add(toolMessage);
            }

            executionContext.Messages.Add(new ChatMessage(ChatRole.User,
                """
                Use the tool execution results above.

                Do not assume or invent values.

                Provide the final answer using ONLY the tool results.
                """));
        }

        executionContext.CancellationToken.ThrowIfCancellationRequested();
        var fallback = await GetModelResponseAsync(client, executionContext, options, MaxToolIterations);

        var fallbackResponse = ToAgentResponse(fallback);
        usages.Add(fallbackResponse.Usage);
        costs.Add(_costResolver.Resolve(fallbackResponse.Usage, fallbackResponse.Cost));
        executionContext.PipelineContext.CurrentOutput = fallback.Text ?? string.Empty;

        PersistAssistantMessage(fallback.Text ?? string.Empty);
        return WithCumulativeUsage(fallbackResponse, usages, costs);
    }

    /// <summary>
    /// One model call. Plain runs (and streaming runs that did not ask for text) use the
    /// non-streaming call exactly as before; otherwise the reply is streamed, text outside tool
    /// calls is published as deltas, and the updates are assembled into the same ChatResponse so
    /// usage, cost and tool handling see no difference.
    /// </summary>
    private static async Task<ChatResponse> GetModelResponseAsync(
        IChatClient client,
        AgentExecutionContext executionContext,
        ChatOptions options,
        int turnIndex)
    {
        var cancellationToken = executionContext.CancellationToken;

        if (!WorkflowProgressSink.TextDeltasRequested)
        {
            return await client.GetResponseAsync(
                executionContext.Messages,
                options,
                cancellationToken);
        }

        var stepName = WorkflowProgressSink.CurrentStepName!;
        var parentName = WorkflowProgressSink.CurrentStepParent;
        var attempt = WorkflowProgressSink.Attempt;
        var filter = new ToolCallTextFilter();
        var updates = new List<ChatResponseUpdate>();

        await foreach (var update in client
            .GetStreamingResponseAsync(executionContext.Messages, options, cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            updates.Add(update);

            var released = filter.Append(update.Text);
            if (released.Length > 0)
            {
                await WorkflowProgressSink.PublishAsync(
                    new TextDeltaProgress(DateTimeOffset.UtcNow, stepName, parentName, attempt, turnIndex, released),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        var tail = filter.Complete();
        if (tail.Length > 0)
        {
            await WorkflowProgressSink.PublishAsync(
                new TextDeltaProgress(DateTimeOffset.UtcNow, stepName, parentName, attempt, turnIndex, tail),
                cancellationToken).ConfigureAwait(false);
        }

        var response = updates.ToChatResponse();

        await WorkflowProgressSink.PublishAsync(
            new ModelTurnCompletedProgress(
                DateTimeOffset.UtcNow,
                stepName,
                parentName,
                attempt,
                turnIndex,
                ToolCallParser.Extract(response.Text).Count),
            cancellationToken).ConfigureAwait(false);

        return response;
    }

    private static AgentResponse WithCumulativeUsage(AgentResponse response, List<AIUsage?> usages, List<AICost?> costs)
        => response with
        {
            Usage = AggregateReportedUsage(usages),
            Cost = CostAggregator.Aggregate(costs)
        };

    private static AIUsage? AggregateReportedUsage(List<AIUsage?> usages)
        => usages.Any(x => x is not null)
            ? new UsageAggregator().Aggregate(usages)
            : null;

    private static Task<AgentResponse> ExecuteAgentAsync(
        IAgent agent,
        PipelineContext context,
        AgentExecutionContext executionContext,
        CancellationToken cancellationToken)
    {
        if (agent is IRuntimeAgentExecutor runtimeAgent)
        {
            return runtimeAgent.RunAsync(
                context,
                executionContext,
                cancellationToken);
        }

        return ExecuteExternalAgentAsync(
            agent,
            context,
            cancellationToken);
    }

    private static async Task<AgentResponse> ExecuteExternalAgentAsync(
        IAgent agent,
        PipelineContext context,
        CancellationToken cancellationToken)
    {
        var hadLifecycleMarker =
            context.Items.TryGetValue(
                PipelineContextKeys.RuntimeAgentLifecycleManaged,
                out var previousLifecycleMarker);

        context.Items[
            PipelineContextKeys.RuntimeAgentLifecycleManaged] =
                true;

        try
        {
            return await agent.RunAsync(
                context.Input,
                cancellationToken);
        }
        finally
        {
            if (hadLifecycleMarker)
            {
                context.Items[
                    PipelineContextKeys.RuntimeAgentLifecycleManaged] =
                    previousLifecycleMarker;
            }
            else
            {
                context.Items.Remove(
                    PipelineContextKeys.RuntimeAgentLifecycleManaged);
            }
        }
    }

    private static bool IsAgentLifecycleManaged(
        PipelineContext context)
        => context.Items.TryGetValue(
                PipelineContextKeys.RuntimeAgentLifecycleManaged,
                out var lifecycleManaged)
            && lifecycleManaged is true;

    private IChatClient ResolveClient(
        string? model = null)
    {
        if (_client is not null)
        {
            return _client;
        }

        if (_clientFactory is null)
        {
            throw new InvalidOperationException(
                "No chat client factory configured.");
        }

        var resolvedModel =
            model ?? _model;

        if (string.IsNullOrWhiteSpace(
            resolvedModel))
        {
            throw new InvalidOperationException(
                "No model configured.");
        }

        return _clientFactory.Create(
            resolvedModel);
    }

    private ChatOptions BuildChatOptions()
    {
        var options = new ChatOptions { MaxOutputTokens = _maxOutputTokens };

        if (_temperature.HasValue)
        {
            options.Temperature =
                _temperature.Value;
        }

        return options;
    }

    private void PersistAssistantMessage(
        string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _memory?.Add(new ChatMessage(
            ChatRole.Assistant,
            text));
    }

    private static IReadOnlyDictionary<string, object?> SnapshotMetadata(
        IDictionary<string, object?> metadata)
        => new Dictionary<string, object?>(metadata);

    private static Dictionary<string, object?> SnapshotPipelineMetadata(
        IDictionary<string, object?> metadata)
    {
        var snapshot = new Dictionary<string, object?>();

        foreach (var item in metadata)
        {
            if (item.Key == PipelineContextKeys.RuntimeEventDispatcher)
            {
                continue;
            }

            if (item.Key == PipelineContextKeys.RuntimeAgentLifecycleManaged)
            {
                continue;
            }

            snapshot[item.Key] = item.Value;
        }

        return snapshot;
    }

    private IRuntimeEventDispatcher ResolveEventDispatcher(
        PipelineContext context)
    {
        if (context.Items.TryGetValue(
                PipelineContextKeys.RuntimeEventDispatcher,
                out var dispatcher)
            && dispatcher is IRuntimeEventDispatcher runtimeEventDispatcher)
        {
            return runtimeEventDispatcher;
        }

        return _eventDispatcher;
    }

    private static Guid? ResolveExecutionId(
        PipelineContext context)
    {
        if (context.Items.TryGetValue(
                PipelineContextKeys.RuntimeExecutionId,
                out var executionId)
            && executionId is Guid value)
        {
            return value;
        }

        return null;
    }

    private static Guid? ResolveBranchId(
        PipelineContext context)
    {
        if (context.Items.TryGetValue(
                PipelineContextKeys.RuntimeBranchId,
                out var branchId)
            && branchId is Guid value)
        {
            return value;
        }

        return null;
    }

    private AgentResponse ToAgentResponse(
        ChatResponse response)
    {
        var model =
            response.ModelId
            ?? _model;

        var provider =
            _provider ?? ProviderModelParser.ExtractProvider(
                model);

        var extractionContext = new UsageExtractionContext
        {
            Model = model ?? string.Empty,
            Provider = provider
        };
        var usage = _usageExtractors.Extract(response, extractionContext);
        AICost? reportedCost = null;
        foreach (var extractor in _reportedCostExtractors)
        {
            try
            {
                var candidate = extractor.Extract(response, extractionContext);
                if (candidate is { Source: AICostSource.ProviderReported,
                    ReportedTotalCost: >= 0m, HasCurrencyConflict: false }
                    && !string.IsNullOrWhiteSpace(candidate.Currency))
                {
                    reportedCost = candidate;
                    break;
                }
            }
            catch (Exception)
            {
                // Optional monetary evidence must not interrupt execution.
            }
        }

        return new AgentResponse
        {
            Text = response.Text ?? string.Empty,
            Model = model,
            Usage = usage,
            Cost = reportedCost
        };
    }

}