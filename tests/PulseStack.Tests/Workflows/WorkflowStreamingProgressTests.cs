using System.Runtime.CompilerServices;
using FluentAssertions;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Conditions;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Tests.Fakes;
using Xunit;

namespace PulseStack.Tests.Workflows;

public sealed class WorkflowStreamingProgressTests
{
    private static async Task<List<WorkflowProgressEvent>> CollectAsync(IWorkflowRuntime runtime, Workflow workflow, PipelineContext? context = null)
    {
        var events = new List<WorkflowProgressEvent>();
        await foreach (var progress in runtime.ExecuteStreamAsync(workflow, context ?? new PipelineContext()))
            events.Add(progress);
        return events;
    }

    [Fact]
    public async Task Sequential_run_reports_started_step_events_and_completed_in_order()
    {
        var workflow = new Workflow("Flow")
            .Add(new FakeAgent("Researcher", "findings"))
            .Add(new FakeAgent("Writer", "draft"));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        events.Select(e => e.GetType().Name).Should().Equal(
            nameof(WorkflowStartedProgress),
            nameof(StepStartedProgress), nameof(StepCompletedProgress),
            nameof(StepStartedProgress), nameof(StepCompletedProgress),
            nameof(WorkflowCompletedProgress));

        events[0].Should().BeOfType<WorkflowStartedProgress>().Which.StepCount.Should().Be(2);
        events.OfType<StepStartedProgress>().Select(e => e.StepName).Should().Equal("Researcher", "Writer");
        events.OfType<StepCompletedProgress>().Select(e => e.Result.Output).Should().Equal("findings", "draft");
        events.OfType<StepStartedProgress>().Should().OnlyContain(e => e.ParentStepName == null);

        var completed = events.Last().Should().BeOfType<WorkflowCompletedProgress>().Subject;
        completed.WorkflowName.Should().Be("Flow");
        completed.Result.Success.Should().BeTrue();
        completed.Result.FinalOutput.Should().Be("draft");
    }

    [Fact]
    public async Task Nested_parallel_branches_report_their_parent_step()
    {
        var workflow = new Workflow("Flow")
            .Add(new ParallelStep("Checks")
                .Add(new FakeAgent("Policy", "policy ok"))
                .Add(new FakeAgent("Risk", "risk low")));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        var started = events.OfType<StepStartedProgress>().ToList();
        started.Single(e => e.StepName == "Checks").ParentStepName.Should().BeNull();
        started.Where(e => e.StepName is "Policy" or "Risk").Should().HaveCount(2)
            .And.OnlyContain(e => e.ParentStepName == "Checks");

        var completed = events.OfType<StepCompletedProgress>().ToList();
        completed.Should().HaveCount(3);
        completed.Last().StepName.Should().Be("Checks");
        events.First().Should().BeOfType<WorkflowStartedProgress>();
        events.Last().Should().BeOfType<WorkflowCompletedProgress>();
    }

    [Fact]
    public async Task Nested_steps_inside_conditional_report_their_parent_step()
    {
        var workflow = new Workflow("Flow")
            .Add(new ConditionalStep(
                "Route",
                new DelegateCondition(_ => true),
                new RunStep(new FakeAgent("Escalate", "escalated"))));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        events.OfType<StepStartedProgress>().Single(e => e.StepName == "Escalate").ParentStepName.Should().Be("Route");
    }

    [Fact]
    public async Task Sequential_top_level_steps_after_a_composite_step_have_no_parent()
    {
        var workflow = new Workflow("Flow")
            .Add(new ParallelStep("Checks")
                .Add(new FakeAgent("Policy", "p"))
                .Add(new FakeAgent("Risk", "r")))
            .Add(new FakeAgent("Summary", "s"))
            .Add(new FakeAgent("Final", "f"));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        var started = events.OfType<StepStartedProgress>().ToDictionary(e => e.StepName, e => e.ParentStepName);
        started["Checks"].Should().BeNull();
        started["Summary"].Should().BeNull();
        started["Final"].Should().BeNull();
        events.OfType<StepCompletedProgress>().Where(e => e.StepName is "Summary" or "Final")
            .Should().OnlyContain(e => e.ParentStepName == null);
    }

    [Fact]
    public async Task Sibling_nested_steps_all_name_the_same_enclosing_parent()
    {
        var workflow = new Workflow("Flow")
            .Add(new ParallelStep("First")
                .Add(new FakeAgent("A1", "a"))
                .Add(new FakeAgent("A2", "b")))
            .Add(new ParallelStep("Second")
                .Add(new FakeAgent("B1", "c"))
                .Add(new FakeAgent("B2", "d")));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        var parents = events.OfType<StepStartedProgress>().ToDictionary(e => e.StepName, e => e.ParentStepName);
        parents["A1"].Should().Be("First");
        parents["A2"].Should().Be("First");
        parents["B1"].Should().Be("Second");
        parents["B2"].Should().Be("Second");
        parents["Second"].Should().BeNull();
    }

    [Fact]
    public async Task Stream_result_matches_execute_result()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        Workflow Build() => new Workflow("Flow").Add(new FakeAgent("A", "one")).Add(new FakeAgent("B", "two"));

        var direct = await runtime.ExecuteAsync(Build(), new PipelineContext());
        var streamed = (await CollectAsync(runtime, Build())).Last().Should().BeOfType<WorkflowCompletedProgress>().Subject.Result;

        streamed.Success.Should().Be(direct.Success);
        streamed.FinalOutput.Should().Be(direct.FinalOutput);
        streamed.Steps.Select(s => s.StepName).Should().Equal(direct.Steps.Select(s => s.StepName));
    }

    [Fact]
    public async Task Plain_execute_publishes_nothing_to_a_later_stream()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        await runtime.ExecuteAsync(new Workflow("Flow").Add(new FakeAgent("A", "one")), new PipelineContext());

        var events = await CollectAsync(runtime, new Workflow("Flow2").Add(new FakeAgent("B", "two")));

        events.OfType<StepStartedProgress>().Select(e => e.StepName).Should().Equal("B");
    }

    [Fact]
    public async Task Stopping_enumeration_early_unwinds_the_run_without_hanging()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var workflow = new Workflow("Flow")
            .Add(new FakeAgent("First", "one"))
            .Add(new FakeAgent("Second", "two"));

        var consume = async () =>
        {
            await foreach (var progress in runtime.ExecuteStreamAsync(workflow, new PipelineContext()))
            {
                if (progress is StepCompletedProgress) break;
            }
        };

        await consume.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Slow_consumer_applies_backpressure_to_step_execution()
    {
        var agent = new CountingAgent();
        var workflow = new Workflow("Flow")
            .Add(new LoopStep(
                "Repeat",
                _ => Enumerable.Range(0, 10_000).Select(static item => (object)item),
                new RunStep(agent)));
        var runtime = WorkflowTestRuntimeFactory.Create();
        await using var events = runtime
            .ExecuteStreamAsync(workflow, new PipelineContext())
            .GetAsyncEnumerator();

        (await events.MoveNextAsync()).Should().BeTrue();
        events.Current.Should().BeOfType<WorkflowStartedProgress>();
        for (var attempt = 0; attempt < 500 && agent.InvocationCount < 4; attempt++)
            await Task.Delay(TimeSpan.FromMilliseconds(10));

        agent.InvocationCount.Should().BeGreaterThanOrEqualTo(4);
        var countWhileConsumerIsPaused = agent.InvocationCount;
        await Task.Delay(TimeSpan.FromMilliseconds(100));
        agent.InvocationCount.Should().Be(countWhileConsumerIsPaused);
    }

    [Fact]
    public async Task Default_interface_implementation_reports_workflow_level_events()
    {
        IWorkflowRuntime runtime = new MinimalRuntime();

        var events = await CollectAsync(runtime, new Workflow("Flow"));

        events.Select(e => e.GetType().Name).Should().Equal(nameof(WorkflowStartedProgress), nameof(WorkflowCompletedProgress));
    }

    private sealed class MinimalRuntime : IWorkflowRuntime
    {
        public Task<WorkflowExecutionResult> ExecuteAsync(
            Workflow workflow, PipelineContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new WorkflowExecutionResult { Success = true });
    }

    private sealed class CountingAgent : IAgent
    {
        private int _invocationCount;

        public string Name => "Counter";

        public int InvocationCount => Volatile.Read(ref _invocationCount);

        public Task<AgentResponse> RunAsync(string input, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _invocationCount);
            return Task.FromResult(new AgentResponse { Text = input });
        }

        public async IAsyncEnumerable<string> StreamAsync(
            string input,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return input;
            await Task.CompletedTask;
        }
    }
}
