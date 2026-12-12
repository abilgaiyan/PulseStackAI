using PulseStack.Abstractions.Agents;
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
            return Task.FromResult(new AgentExecutionResult { Success = ++Attempts == 2 });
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
                Exception = success ? null : new InvalidOperationException("secret-token")
            });
        }
    }
}
