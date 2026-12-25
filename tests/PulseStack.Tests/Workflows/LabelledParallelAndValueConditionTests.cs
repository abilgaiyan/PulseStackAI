using FluentAssertions;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Conditions;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Abstractions.Workflows.Values;
using PulseStack.Core.Runtime.Realization.Binding;
using PulseStack.Tests.Fakes;
using Xunit;

namespace PulseStack.Tests.Workflows;

public sealed class LabelledParallelAndValueConditionTests
{
    private static ICondition Resolve(ValueConditionDefinition definition) =>
        new ConditionBindingResolver(new ConditionBindingCatalog([])).Resolve(definition);

    private static ValueConditionDefinition OnLiteral(
        string? literal, ValueConditionOperator op, string? operand = null, bool ignoreCase = false, bool negate = false) =>
        new()
        {
            Value = new LiteralValueDefinition { Value = literal },
            Operator = op,
            Operand = operand,
            IgnoreCase = ignoreCase,
            Negate = negate
        };

    [Fact]
    public async Task Labelled_parallel_joins_branches_as_markdown_sections_in_authored_order()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var parallel = new ParallelStep(WorkflowStepId.New(), "Checks", labelOutputs: true)
            .Add(new FakeAgent("Policy", "policy ok"))
            .Add(new FakeAgent("Risk", "risk low"));

        var result = await runtime.ExecuteAsync(new Workflow("Workflow").Add(parallel), new PipelineContext());

        var nl = Environment.NewLine;
        result.Success.Should().BeTrue();
        result.FinalOutput.Should().Be($"## Policy{nl}policy ok{nl}{nl}## Risk{nl}risk low");
    }

    [Fact]
    public async Task Unlabelled_parallel_keeps_the_plain_newline_join()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var parallel = new ParallelStep("Checks")
            .Add(new FakeAgent("Policy", "policy ok"))
            .Add(new FakeAgent("Risk", "risk low"));

        var result = await runtime.ExecuteAsync(new Workflow("Workflow").Add(parallel), new PipelineContext());

        result.FinalOutput.Should().Be($"policy ok{Environment.NewLine}risk low");
    }

    [Theory]
    [InlineData("APPROVED", ValueConditionOperator.Equals, "APPROVED", false, false, true)]
    [InlineData("APPROVED", ValueConditionOperator.Equals, "approved", false, false, false)]
    [InlineData("APPROVED", ValueConditionOperator.Equals, "approved", true, false, true)]
    [InlineData("risk is high today", ValueConditionOperator.Contains, "HIGH", true, false, true)]
    [InlineData("risk is high today", ValueConditionOperator.Contains, "HIGH", false, false, false)]
    [InlineData("risk is high today", ValueConditionOperator.Contains, "high", false, true, false)]
    [InlineData("APPROVED: yes", ValueConditionOperator.StartsWith, "approved", true, false, true)]
    [InlineData("no APPROVED", ValueConditionOperator.StartsWith, "APPROVED", false, false, false)]
    [InlineData("   ", ValueConditionOperator.IsEmpty, null, false, false, true)]
    [InlineData(null, ValueConditionOperator.IsEmpty, null, false, false, true)]
    [InlineData("text", ValueConditionOperator.IsEmpty, null, false, false, false)]
    [InlineData("text", ValueConditionOperator.IsEmpty, null, false, true, true)]
    public async Task Value_condition_evaluates_operators(
        string? literal, ValueConditionOperator op, string? operand, bool ignoreCase, bool negate, bool expected)
    {
        var condition = Resolve(OnLiteral(literal, op, operand, ignoreCase, negate));

        (await condition.EvaluateAsync(new PipelineContext())).Should().Be(expected);
    }

    [Fact]
    public async Task Value_condition_routes_on_a_parallel_branch_output()
    {
        var runtime = WorkflowTestRuntimeFactory.Create();
        var condition = Resolve(new ValueConditionDefinition
        {
            Value = new ContextItemValueDefinition { Key = StepOutputKeys.For("Risk") },
            Operator = ValueConditionOperator.Contains,
            Operand = "high",
            IgnoreCase = true
        });
        var workflow = new Workflow("Workflow")
            .Add(new ParallelStep(WorkflowStepId.New(), "Checks", labelOutputs: true)
                .Add(new FakeAgent("Policy", "policy ok"))
                .Add(new FakeAgent("Risk", "Risk is HIGH")))
            .Add(new ConditionalStep(
                "Route",
                condition,
                new RunStep(new FakeAgent("Escalate", "escalated")),
                new RunStep(new FakeAgent("AutoApprove", "approved"))));

        var result = await runtime.ExecuteAsync(workflow, new PipelineContext());

        result.Success.Should().BeTrue();
        result.FinalOutput.Should().Be("escalated");
    }
}
