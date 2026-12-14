using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Conditions;
using PulseStack.Abstractions.Workflows.Routing;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Composition;
using PulseStack.Tests.Fakes;
using Xunit;

namespace PulseStack.Tests.Workflows;

public sealed class StepFailureTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_reports_safe_terminal_failure(bool success)
    {
        var step = new RunStep(new FakeAgent("Research", "output"));
        var executor = new RunStepExecutor(new StubRuntime(success));
        var result = await executor.ExecuteAsync(step, new PipelineContext());

        Assert.Equal(success, result.Success);
        Assert.Equal(0.01m, result.Cost!.TotalCost);
        if (success)
        {
            Assert.Empty(result.Failures);
            Assert.Null(result.Failure);
        }
        else
        {
            var failure = Assert.Single(result.Failures);
            Assert.Equal(step.Id, failure.StepId);
            Assert.Equal(step.Name, failure.StepName);
            Assert.Equal("AgentExecutionFailed", failure.Code);
            Assert.DoesNotContain("secret-token", failure.Message);
            Assert.Same(failure, result.Failure);
        }
    }

    [Fact]
    public async Task Run_preserves_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var executor = new RunStepExecutor(new StubRuntime(false));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            executor.ExecuteAsync(new RunStep(new FakeAgent("Research", "output")),
                new PipelineContext(), cancellation.Token));
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("conditional")]
    [InlineData("loop")]
    [InlineData("switch")]
    public async Task Composite_preserves_origin(string kind)
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var resolver = new StepExecutorResolver([new RunStepExecutor(new StubRuntime(false))]);
        (IWorkflowStep Step, IStepExecutor Executor) selection = kind switch
        {
            "retry" => (new RetryStep("retry", child), new RetryStepExecutor(resolver)),
            "conditional" => (new ConditionalStep("if", new AlwaysTrue(), child), new ConditionalStepExecutor(resolver)),
            "loop" => (new LoopStep("loop", _ => new object[] { 1 }, child), new LoopStepExecutor(resolver)),
            _ => (new SwitchStep("switch", _ => "match", [new SwitchCase("match", child)]), new SwitchStepExecutor(resolver))
        };

        var result = await selection.Executor.ExecuteAsync(selection.Step, new PipelineContext());
        Assert.False(result.Success);
        Assert.Equal(child.Id, Assert.Single(result.Failures).StepId);
        Assert.NotNull(result.Cost);
        Assert.False(result.Cost.IsPartial);
        Assert.Equal(result.Usage!.TotalTokens / 7m * 0.01m, result.Cost.TotalCost);
    }

    [Fact]
    public async Task Parallel_preserves_all_failures_in_authored_order()
    {
        var first = new RunStep(new FakeAgent("same", "output"));
        var second = new RunStep(new FakeAgent("same", "output"));
        var step = new ParallelStep("parallel").Add(first).Add(second);
        var resolver = new StepExecutorResolver([new RunStepExecutor(new StubRuntime(false))]);
        var result = await new ParallelStepExecutor(resolver).ExecuteAsync(step, new PipelineContext());
        Assert.False(result.Success);
        Assert.Equal(new[] { first.Id, second.Id }, result.Failures.Select(x => x.StepId));
    }

    [Fact]
    public async Task Retry_success_does_not_report_terminal_failure()
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var runtime = new RecoveringRuntime();
        var resolver = new StepExecutorResolver([new RunStepExecutor(runtime)]);
        var result = await new RetryStepExecutor(resolver).ExecuteAsync(
            new RetryStep("retry", child, 2), new PipelineContext());
        Assert.True(result.Success);
        Assert.Empty(result.Failures);
        Assert.Equal(2, runtime.Attempts);
        Assert.Equal(14L, result.Usage!.TotalTokens);
        Assert.Equal(0.02m, result.Cost!.TotalCost);
    }

    [Fact]
    public void Usage_aggregation_preserves_partial_reporting()
    {
        var result = new UsageAggregator().Aggregate(
            [new AIUsage { PromptTokens = 5, CompletionTokens = 2 }, null]);
        Assert.Equal(7L, result.TotalTokens);
        Assert.True(result.IsPartial);
        Assert.True(new UsageAggregator().Aggregate([result]).IsPartial);
    }

    [Fact]
    public async Task Loop_aggregates_all_iterations()
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var resolver = new StepExecutorResolver([new RunStepExecutor(new StubRuntime(true))]);
        var result = await new LoopStepExecutor(resolver).ExecuteAsync(
            new LoopStep("loop", _ => new object[] { 1, 2, 3 }, child), new PipelineContext());
        Assert.True(result.Success);
        Assert.Equal(21L, result.Usage!.TotalTokens);
        Assert.Equal(0.03m, result.Cost!.TotalCost);
        Assert.False(result.Usage.IsPartial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Workflow_metrics_include_composite_usage_once(bool success)
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var run = new RunStepExecutor(new StubRuntime(success));
        var resolver = new StepExecutorResolver([run]);
        var parallel = new ParallelStep("parallel").Add(child)
            .Add(new RunStep(new FakeAgent("second", "output")));
        var workflow = new Workflow("metrics")
            .Add(new RetryStep("retry", child, 2))
            .Add(new LoopStep("loop", _ => new object[] { 1, 2, 3 }, child))
            .Add(parallel);
        var runtime = new WorkflowRuntime(
            [run, new RetryStepExecutor(resolver), new LoopStepExecutor(resolver),
                new ParallelStepExecutor(resolver)], new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(workflow, new PipelineContext());

        Assert.Equal(success, result.Success);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal(success ? 0.06m : 0.05m, result.Cost!.TotalCost);
        Assert.False(result.Cost.IsPartial);
        Assert.Equal(result.Steps.Sum(x => x.Usage!.TotalTokens), result.Usage!.TotalTokens);
        Assert.Equal(success ? 7L : 14L, result.Steps[0].Usage!.TotalTokens);
        Assert.Equal(14L, result.Steps[2].Usage!.TotalTokens);
        Assert.False(result.Usage.IsPartial);
        Assert.True(result.Duration is { } duration && duration >= TimeSpan.Zero);
        Assert.All(result.Steps, step =>
        {
            Assert.True(step.Duration is { } elapsed && elapsed >= TimeSpan.Zero &&
                elapsed <= result.Duration!.Value);
            Assert.Equal(success, step.Success);
            Assert.Equal(success, step.Failures.Count == 0);
        });
    }

    [Fact]
    public async Task Nested_workflow_usage_is_not_counted_twice()
    {
        var run = new RunStepExecutor(new StubRuntime(true));
        var innerRuntime = new WorkflowRuntime([run], new RuntimeEventDispatcher());
        var nested = new Workflow("nested")
            .Add(new RunStep(new FakeAgent("first", "output")))
            .Add(new RunStep(new FakeAgent("second", "output")));
        var outer = new Workflow("outer").Add(nested);
        var runtime = new WorkflowRuntime(
            [new WorkflowStepExecutor(new Lazy<IWorkflowRuntime>(() => innerRuntime))],
            new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(outer, new PipelineContext());

        Assert.True(result.Success);
        Assert.Equal(14L, result.Usage!.TotalTokens);
        Assert.Same(Assert.Single(result.Steps).Usage, result.Usage);
        Assert.Equal(0.02m, result.Cost!.TotalCost);
        Assert.Same(result.Steps[0].Cost, result.Cost);
        Assert.NotNull(result.Steps[0].Duration);
        Assert.NotNull(result.Duration);
    }

    [Fact]
    public async Task Skipped_conditional_has_duration_without_usage()
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var resolver = new StepExecutorResolver([]);
        var workflow = new Workflow("skip")
            .Add(new ConditionalStep("if", new AlwaysFalse(), child));
        var runtime = new WorkflowRuntime(
            [new ConditionalStepExecutor(resolver)], new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(workflow, new PipelineContext());

        Assert.True(result.Success);
        var step = Assert.Single(result.Steps);
        Assert.Null(step.Usage);
        Assert.True(step.IsSkipped);
        Assert.Null(step.Cost);
        Assert.Null(result.Cost);
        Assert.Null(result.Usage);
        Assert.NotNull(step.Duration);
        Assert.Empty(step.Failures);
    }

    [Fact]
    public async Task Custom_nested_runtime_without_aggregate_uses_step_usage()
    {
        var nested = new Workflow("nested");
        var runtime = new WorkflowRuntime(
            [new WorkflowStepExecutor(new Lazy<IWorkflowRuntime>(() => new LegacyRuntime()))],
            new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(
            new Workflow("outer").Add(nested), new PipelineContext());

        Assert.True(result.Success);
        Assert.Equal(7L, result.Usage!.TotalTokens);
        Assert.True(result.Usage.IsPartial);
        Assert.Equal(0.01m, result.Cost!.TotalCost);
        Assert.True(result.Cost.IsPartial);
    }

    [Fact]
    public async Task Parallel_metrics_cover_overlapping_children()
    {
        var child = new RunStep(new FakeAgent("first", "output"));
        var gate = new OverlappingExecutor();
        var resolver = new StepExecutorResolver([gate]);
        var parallel = new ParallelStep("parallel").Add(child)
            .Add(new RunStep(new FakeAgent("second", "output")));
        var runtime = new WorkflowRuntime(
            [new ParallelStepExecutor(resolver)], new RuntimeEventDispatcher());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await runtime.ExecuteAsync(
            new Workflow("outer").Add(parallel), new PipelineContext(), timeout.Token);

        Assert.Equal(2, gate.Entered);
        Assert.True(result.Success);
        Assert.Equal(14L, result.Usage!.TotalTokens);
        var step = Assert.Single(result.Steps);
        Assert.True(step.Duration is { } elapsed && elapsed >= TimeSpan.Zero &&
            elapsed <= result.Duration!.Value);
    }

    [Theory]
    [InlineData("empty-loop")]
    [InlineData("unmatched-switch")]
    [InlineData("empty-workflow")]
    [InlineData("nested-skipped")]
    [InlineData("default-switch")]
    public async Task Workflow_accounts_for_only_executed_children(string scenario)
    {
        var child = new RunStep(new FakeAgent("child", "output"));
        var run = new RunStepExecutor(new StubRuntime(true));
        var resolver = new StepExecutorResolver([run]);
        var conditional = new ConditionalStepExecutor(resolver);
        var innerRuntime = new WorkflowRuntime([run, conditional], new RuntimeEventDispatcher());
        IWorkflowStep selected = scenario switch
        {
            "empty-loop" => new LoopStep("empty", _ => Array.Empty<object>(), child),
            "unmatched-switch" => new SwitchStep("switch", _ => "missing", [new SwitchCase("match", child)]),
            "empty-workflow" => new Workflow("empty"),
            "nested-skipped" => new Workflow("nested").Add(new ConditionalStep("skip", new AlwaysFalse(), child)),
            _ => new SwitchStep("switch", _ => "missing", [], child)
        };
        var runtime = new WorkflowRuntime(
            [run, new LoopStepExecutor(resolver), new SwitchStepExecutor(resolver),
                new WorkflowStepExecutor(new Lazy<IWorkflowRuntime>(() => innerRuntime))],
            new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(
            new Workflow("outer").Add(child).Add(selected), new PipelineContext());

        Assert.True(result.Success);
        var skipped = scenario != "default-switch";
        Assert.Equal(skipped, result.Steps[1].IsSkipped);
        Assert.Equal(skipped ? 0.01m : 0.02m, result.Cost!.TotalCost);
        Assert.Equal(skipped ? 7L : 14L, result.Usage!.TotalTokens);
        Assert.False(result.Usage.IsPartial);
        Assert.False(result.Cost.IsPartial);
        if (skipped)
            Assert.Null(result.Steps[1].Cost);
    }

    [Fact]
    public async Task Pipeline_step_forwards_aggregate_cost_once()
    {
        var cost = new AICost { PromptCost = 0.03m, IsPartial = true };
        var pipeline = new AccountingPipelineStep(cost);
        var runtime = new WorkflowRuntime(
            [new PipelineStepExecutor()], new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(
            new Workflow("outer").Add(pipeline), new PipelineContext());

        Assert.True(result.Success);
        Assert.Same(cost, Assert.Single(result.Steps).Cost);
        Assert.Same(cost, result.Cost);
        Assert.Equal(1, pipeline.Calls);
        Assert.Equal(7L, result.Usage!.TotalTokens);
    }

    private sealed class AccountingPipelineStep(AICost cost) : IAgentPipeline, IWorkflowStep
    {
        public string Name => "pipeline";
        public WorkflowStepId Id { get; } = WorkflowStepId.New();
        public IReadOnlyList<IWorkflowStep> Children => [];
        public int Calls { get; private set; }

        public Task<PipelineExecutionResult> RunDetailedAsync(
            PipelineContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(new PipelineExecutionResult
            {
                Success = true,
                TotalCost = cost,
                TotalUsage = new AIUsage { PromptTokens = 7 }
            });
        }

        public Task<PipelineExecutionResult> RunDetailedAsync(
            string input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PipelineResult> RunAsync(
            string input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PipelineResult> RunAsync(
            PipelineContext context, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workflow_preserves_interruption_contract(bool cancelled)
    {
        using var cancellation = new CancellationTokenSource();
        var executor = new InterruptingStepExecutor(cancelled, cancellation);
        var runtime = new WorkflowRuntime([executor], new RuntimeEventDispatcher());
        var workflow = new Workflow("interrupted")
            .Add(new RunStep(new FakeAgent("first", "output")))
            .Add(new RunStep(new FakeAgent("second", "output")));

        if (cancelled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                runtime.ExecuteAsync(workflow, new PipelineContext(), cancellation.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.ExecuteAsync(workflow, new PipelineContext(), cancellation.Token));

        Assert.Equal(2, executor.Calls);
    }

    private sealed class InterruptingStepExecutor(bool cancelled, CancellationTokenSource cancellation) : IStepExecutor
    {
        public int Calls { get; private set; }

        public bool CanExecute(IWorkflowStep step) => true;

        public Task<StepExecutionResult> ExecuteAsync(
            IWorkflowStep step, PipelineContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls == 1)
                return Task.FromResult(new StepExecutionResult
                {
                    StepName = step.Name,
                    Success = true,
                    Cost = new AICost { PromptCost = 0.01m },
                    Usage = new AIUsage { PromptTokens = 7 }
                });

            if (cancelled)
            {
                cancellation.Cancel();
                return Task.FromCanceled<StepExecutionResult>(cancellationToken);
            }

            return Task.FromException<StepExecutionResult>(new InvalidOperationException("interrupted"));
        }
    }

    private sealed class OverlappingExecutor : IStepExecutor
    {
        private readonly TaskCompletionSource _bothEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;
        public int Entered => _entered;
        public bool CanExecute(IWorkflowStep step) => step is RunStep;

        public async Task<StepExecutionResult> ExecuteAsync(
            IWorkflowStep step, PipelineContext context, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _entered) == 2)
                _bothEntered.TrySetResult();
            await _bothEntered.Task.WaitAsync(cancellationToken);
            return new StepExecutionResult
            {
                StepName = step.Name, Success = true,
                Usage = new AIUsage { PromptTokens = 5, CompletionTokens = 2 }
            };
        }
    }

    private sealed class LegacyRuntime : IWorkflowRuntime
    {
        public Task<WorkflowExecutionResult> ExecuteAsync(
            Workflow workflow, PipelineContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new WorkflowExecutionResult
            {
                Success = true,
                Steps = [
                    new StepExecutionResult { Success = true, Usage = new AIUsage { PromptTokens = 7 }, Cost = new AICost { PromptCost = 0.01m } },
                    new StepExecutionResult { Success = true }
                ]
            });
    }

    private sealed class AlwaysFalse : ICondition
    {
        public string Name => "false";
        public ValueTask<bool> EvaluateAsync(PipelineContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(false);
    }

    private sealed class AlwaysTrue : ICondition
    {
        public string Name => "true";
        public ValueTask<bool> EvaluateAsync(PipelineContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(true);
    }

    private sealed class RecoveringRuntime : IAgentExecutionRuntime
    {
        public int Attempts { get; private set; }

        public Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context,
            AgentExecutionContext executionContext, PipelineExecutionPolicy policy,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AgentExecutionResult { Success = ++Attempts == 2, Cost = new AICost { PromptCost = 0.01m }, Usage = new AIUsage { PromptTokens = 5, CompletionTokens = 2 } });
        }
    }

    private sealed class StubRuntime(bool success) : IAgentExecutionRuntime
    {
        public Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context,
            AgentExecutionContext executionContext, PipelineExecutionPolicy policy,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AgentExecutionResult
            {
                Success = success,
                Cost = new AICost { PromptCost = 0.01m },
                Usage = new AIUsage { PromptTokens = 5, CompletionTokens = 2 },
                Exception = success ? null : new InvalidOperationException("secret-token")
            });
        }
    }
}
