using FluentAssertions;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Tests.Fakes;
using Xunit;

namespace PulseStack.Tests.Workflows;

public sealed class StepOutputRecordingTests
{
    [Fact]
    public async Task Run_steps_record_output_under_the_agent_name()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var workflow = new Workflow("Workflow")
            .Add(new FakeAgent("Researcher", "findings"))
            .Add(new FakeAgent("Writer", "draft"));
        var context = new PipelineContext();

        var result = await runtime.ExecuteAsync(workflow, context);

        result.Success.Should().BeTrue();
        context.Items[StepOutputKeys.For("Researcher")].Should().Be("findings");
        context.Items[StepOutputKeys.For("Writer")].Should().Be("draft");
    }

    [Fact]
    public async Task Parallel_records_each_branch_and_its_own_joined_output()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var workflow = new Workflow("Workflow")
            .Add(new ParallelStep("Checks")
                .Add(new FakeAgent("Policy", "policy ok"))
                .Add(new FakeAgent("Risk", "risk low")));
        var context = new PipelineContext();

        var result = await runtime.ExecuteAsync(workflow, context);

        result.Success.Should().BeTrue();
        context.Items[StepOutputKeys.For("Policy")].Should().Be("policy ok");
        context.Items[StepOutputKeys.For("Risk")].Should().Be("risk low");
        var joined = context.Items[StepOutputKeys.For("Checks")].Should().BeOfType<string>().Subject;
        joined.Should().Contain("policy ok").And.Contain("risk low");
    }

    [Fact]
    public async Task Many_parallel_branches_record_without_losing_outputs()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var parallel = new ParallelStep("Many");
        for (var i = 0; i < 50; i++)
            parallel.Add(new FakeAgent($"Agent{i}", $"out{i}"));
        var context = new PipelineContext();

        var result = await runtime.ExecuteAsync(new Workflow("Workflow").Add(parallel), context);

        result.Success.Should().BeTrue();
        for (var i = 0; i < 50; i++)
            context.Items[StepOutputKeys.For($"Agent{i}")].Should().Be($"out{i}");
    }

    [Fact]
    public void Key_requires_a_name()
    {
        StepOutputKeys.For("Researcher").Should().Be("step:Researcher:output");
        Assert.Throws<ArgumentException>(() => StepOutputKeys.For(" "));
    }
}
