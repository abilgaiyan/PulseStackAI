using FluentAssertions;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Tests.Fakes;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;
using PulseStack.Agents.Runtime.Composition;
using PulseStack.Agents.Runtime.Diagnostics;

using Xunit;

namespace PulseStack.Tests.Workflows;

public class WorkflowRuntimeTests
{
    [Fact]
    public async Task Workflow_Should_Execute_Step()
    {
        // Arrange

        var workflow =
            new Workflow(
                "Workflow")
            .Add(
                new TestWorkflowStep(
                    "Research"));

        var dispatcher = new RuntimeEventDispatcher();
        var runtime =
            new WorkflowRuntime(
                [
                    new FakeStepExecutor()
                ], dispatcher);

        var context =
            new PipelineContext
            {
                Input = "Test",
                CurrentOutput = "Test"
            };

        // Act

        var result =
            await runtime.ExecuteAsync(
                workflow,
                context);

        // Assert

        result.Success.Should().BeTrue();

        result.Steps.Should().ContainSingle();
        Assert.True(result.Steps[0].Duration is { } duration && duration >= TimeSpan.Zero);

        result.Steps[0]
            .StepName
            .Should()
            .Be("Research");

        result.FinalOutput
            .Should()
            .Be("Research");
    }

   [Fact]
   public async Task Workflow_Should_Execute_Steps_In_Order()
   {
        // Arrange

        var executionOrder =
            new List<string>();

        var dispatcher = new RuntimeEventDispatcher();            

        var workflow =
            new Workflow(
                "Workflow")
            .Add(
                new TestWorkflowStep(
                    "First"))
            .Add(
                new TestWorkflowStep(
                    "Second"))
            .Add(
                new TestWorkflowStep(
                    "Third"));

        var runtime =
            new WorkflowRuntime(
                [
                    new FakeStepExecutor(
                        executionOrder)
                ], dispatcher);

        var context =
            new PipelineContext
            {
                Input = "Test",
                CurrentOutput = "Test"
            };

        // Act

        await runtime.ExecuteAsync(
            workflow,
            context);

        // Assert

        executionOrder.Should().Equal(
            [
                "First",
                "Second",
                "Third"
            ]);
    }
    [Fact]
    public async Task Timing_preserves_failed_result_and_diagnostics()
    {
        var step = new TestWorkflowStep("failure");
        var original = new StepExecutionResult
        {
            StepName = step.Name,
            Success = false,
            Output = "output",
            Usage = new AIUsage { PromptTokens = 5 },
            Failures = [new StepFailure(step.Id, step.Name, "Failure", "Failed")]
        };
        var measured = await StepExecutionTiming.ExecuteAsync(
            new ResultExecutor(original), step, new PipelineContext());

        Assert.False(measured.Success);
        Assert.Equal(original.StepName, measured.StepName);
        Assert.Equal(original.Output, measured.Output);
        Assert.Same(original.Usage, measured.Usage);
        Assert.Same(original.Failures, measured.Failures);
        Assert.True(measured.Duration is { } duration && duration >= TimeSpan.Zero);
        Assert.Null(original.Duration);
    }

    [Fact]
    public async Task Timing_propagates_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StepExecutionTiming.ExecuteAsync(
                new ResultExecutor(new StepExecutionResult()),
                new TestWorkflowStep("cancelled"), new PipelineContext(), cancellation.Token));
    }

    [Fact]
    public async Task Workflow_aggregates_top_level_usage_and_measures_duration()
    {
        var workflow = new Workflow("metrics")
            .Add(new TestWorkflowStep("first"))
            .Add(new TestWorkflowStep("second"));
        var runtime = new WorkflowRuntime(
            [new ResultExecutor(new StepExecutionResult
            {
                Success = true,
                Usage = new AIUsage { PromptTokens = 5, CompletionTokens = 2 }
            })], new RuntimeEventDispatcher());

        var result = await runtime.ExecuteAsync(workflow, new PipelineContext());

        Assert.True(result.Success);
        Assert.Equal(14L, result.Usage!.TotalTokens);
        Assert.False(result.Usage.IsPartial);
        Assert.True(result.Duration is { } duration && duration >= TimeSpan.Zero);
        Assert.All(result.Steps, step =>
            Assert.True(step.Duration is { } elapsed && elapsed <= result.Duration!.Value));
    }

    [Fact]
    public async Task Empty_workflow_has_duration_but_no_reported_usage()
    {
        var runtime = new WorkflowRuntime([], new RuntimeEventDispatcher());
        var result = await runtime.ExecuteAsync(new Workflow("empty"), new PipelineContext());

        Assert.True(result.Success);
        Assert.Empty(result.Steps);
        Assert.Null(result.Usage);
        Assert.True(result.Duration is { } duration && duration >= TimeSpan.Zero);
    }

    private sealed class ResultExecutor(StepExecutionResult result) : IStepExecutor
    {
        public bool CanExecute(IWorkflowStep step) => true;

        public Task<StepExecutionResult> ExecuteAsync(
            IWorkflowStep step, PipelineContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(result);
        }
    }

    private sealed class TestWorkflowStep
        : IWorkflowStep
    {
        public WorkflowStepId Id { get; } = WorkflowStepId.New();
        public TestWorkflowStep(
            string name)
        {
            Name = name;
        }

        public string Name { get; }

        public IReadOnlyList<IWorkflowStep> Children => [];
    }

    [Fact]
    public async Task Workflow_Should_Throw_When_No_Executor_Exists()
    {
        var workflow =
            new Workflow(
                "Workflow")
            .Add(
                new TestWorkflowStep(
                    "Unknown"));

        var dispatcher = new RuntimeEventDispatcher();

        var runtime =
            new WorkflowRuntime([], dispatcher);

        var context =
            new PipelineContext();

        Func<Task> act =
            async () =>
                await runtime.ExecuteAsync(
                    workflow,
                    context);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage(
                "*No executor registered*");
    }    
}