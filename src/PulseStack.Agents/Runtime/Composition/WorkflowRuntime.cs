using PulseStack.Agents.Runtime.Costing;
using System.Diagnostics;
using PulseStack.Agents.Runtime.Usage;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Agents.Runtime.Diagnostics.Events;

namespace PulseStack.Agents.Runtime.Composition;

internal sealed class WorkflowRuntime
    : IWorkflowRuntime
{
    private const int ProgressEventBufferCapacity = 8;

    private readonly IReadOnlyList<IStepExecutor> _executors;
    private readonly IRuntimeEventDispatcher _eventDispatcher;

    public WorkflowRuntime(
        IEnumerable<IStepExecutor> executors,
        IRuntimeEventDispatcher eventDispatcher)
    {
        _executors = executors.ToList();
        _eventDispatcher = eventDispatcher ?? throw new ArgumentNullException(nameof(eventDispatcher));
    }

    public Task<WorkflowExecutionResult> ExecuteAsync(
        Workflow workflow,
        PipelineContext context,
        CancellationToken cancellationToken = default)
        => ExecuteCoreAsync(workflow, context, cancellationToken);

    public IAsyncEnumerable<WorkflowProgressEvent> ExecuteStreamAsync(
        Workflow workflow,
        PipelineContext context,
        CancellationToken cancellationToken = default)
        => ExecuteStreamAsync(workflow, context, new WorkflowStreamOptions(), cancellationToken);

    public async IAsyncEnumerable<WorkflowProgressEvent> ExecuteStreamAsync(
        Workflow workflow,
        PipelineContext context,
        WorkflowStreamOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(context);

        var channel = Channel.CreateBounded<WorkflowProgressEvent>(
            new BoundedChannelOptions(ProgressEventBufferCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // The producer runs on its own async flow so the ambient sink never leaks to the caller.
        var producer = Task.Run(async () =>
        {
            try
            {
                using (WorkflowProgressSink.Begin(channel.Writer, options))
                {
                    await WorkflowProgressSink.PublishAsync(
                            new WorkflowStartedProgress(DateTimeOffset.UtcNow, workflow.Name, workflow.Steps.Count),
                            cancellation.Token)
                        .ConfigureAwait(false);

                    var result = await ExecuteCoreAsync(workflow, context, cancellation.Token).ConfigureAwait(false);

                    await WorkflowProgressSink.PublishAsync(
                            new WorkflowCompletedProgress(DateTimeOffset.UtcNow, workflow.Name, result),
                            cancellation.Token)
                        .ConfigureAwait(false);
                }

                channel.Writer.TryComplete();
            }
            catch (Exception exception)
            {
                channel.Writer.TryComplete(exception);
            }
        }, CancellationToken.None);

        try
        {
            await foreach (var progress in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return progress;
        }
        finally
        {
            // Consumer stopped early or faulted: cancel the run and wait for it to unwind.
            cancellation.Cancel();
            await producer.ConfigureAwait(false);
        }
    }

    private async Task<WorkflowExecutionResult> ExecuteCoreAsync(
        Workflow workflow,
        PipelineContext context,
        CancellationToken cancellationToken)
    {

        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(context);

        var startedTimestamp = Stopwatch.GetTimestamp();
        var executionId = Guid.NewGuid();

        var startedAt = DateTimeOffset.UtcNow;

       
        _eventDispatcher.Dispatch(
            new WorkflowStartedEvent(
                executionId,
                startedAt,
                workflow.Name,
                workflow.Steps.Count));

        var results =
            new List<StepExecutionResult>();

        foreach (var step in workflow.Steps)
        {
            var executor =
                _executors.FirstOrDefault(
                    x => x.CanExecute(step));

            if (executor is null)
            {
                throw new InvalidOperationException(
                    $"No executor registered for step '{step.Name}'.");
            }

            _eventDispatcher.Dispatch(
                new StepstartedEvent(
                    executionId,
                    DateTimeOffset.UtcNow,
                    step.Name,
                    step.GetType().Name));

            var result =
                await StepExecutionTiming.ExecuteAsync(
                    executor,
                    step,
                    context,
                    cancellationToken);

            _eventDispatcher.Dispatch(
                new StepCompletedEvent(
                    executionId,
                    DateTimeOffset.UtcNow,
                    step.Name,
                    step.GetType().Name,
                    result.Success));

            results.Add(result);                    
        }

        var success =  results.All(x => x.Success);
        var completedAt = DateTimeOffset.UtcNow;

        _eventDispatcher.Dispatch(
            new WorkflowCompletedEvent(
                executionId,
                completedAt,
                workflow.Name,
                success));

        return new WorkflowExecutionResult
        {
            Success = success,

            FinalOutput = context.CurrentOutput ?? string.Empty,

            Steps = results,
            Cost = CostAggregator.Aggregate(results.Where(x => !x.IsSkipped).Select(x => x.Cost)),
            Usage = results.Any(x => !x.IsSkipped && x.Usage is not null)
                ? new UsageAggregator().Aggregate(results.Where(x => !x.IsSkipped).Select(x => x.Usage))
                : null,
            Duration = Stopwatch.GetElapsedTime(startedTimestamp)
        };
    }
}
