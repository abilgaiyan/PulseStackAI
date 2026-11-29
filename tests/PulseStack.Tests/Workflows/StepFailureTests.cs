using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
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
