using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using System.Reflection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Realization.Application;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;
using PulseStack.Core.Runtime.Invocation.Application;
using Xunit;

namespace PulseStack.Tests.Runtime.Invocation.Application;

public sealed class ApplicationInvocationResultProjectorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Project_ShouldPreserveExactCompletedResultAndApplicationProvenance(bool success)
    {
        var application = Application();
        var first = new StepExecutionResult
        {
            StepName = "first",
            Success = true,
            Output = null,
            Usage = null
        };
        var failure = new StepFailure(WorkflowStepId.New(), "second", "AgentExecutionFailed", "Safe failure");
        var second = new StepExecutionResult
        {
            StepName = "second",
            Success = false,
            Output = "output",
            Failures = [failure]
        };
        var steps = new List<StepExecutionResult> { first, second };
        var execution = new WorkflowExecutionResult
        {
            Success = success,
            FinalOutput = "  exact final output  ",
            Steps = steps,
            Duration = TimeSpan.FromSeconds(2),
            Usage = new AIUsage { PromptTokens = 5, IsPartial = true },
            Cost = new AICost { PromptCost = 0.01m, IsPartial = true }
        };

        var result = ApplicationInvocationResultProjector.Project(application, execution);

        Assert.Equal(execution.Duration, result.Duration);
        Assert.Same(execution.Usage, result.Usage);
        Assert.Same(execution.Cost, result.Cost);
        Assert.Same(application.Project, result.Project);
        Assert.Same(application.EntryWorkflow, result.EntryWorkflow);
        Assert.Equal(success, result.Success);
        Assert.Equal("  exact final output  ", result.FinalOutput);
        Assert.Equal(new[] { first, second }, result.Steps);
        Assert.Same(first, result.Steps[0]);
        Assert.Same(second, result.Steps[1]);
        Assert.Same(failure, Assert.Single(result.Steps[1].Failures));

        steps.Clear();
        Assert.Equal(new[] { first, second }, result.Steps);
    }

    [Fact]
    public void Project_ShouldRejectNullApplicationAsPublicInputError()
    {
        Assert.Throws<ArgumentNullException>(
            () => ApplicationInvocationResultProjector.Project(
                null!,
                new WorkflowExecutionResult()));
    }

    [Fact]
    public void Project_ShouldClassifyNullExecutionResultAsMalformedPredecessorOutput()
    {
        Assert.Throws<InvalidOperationException>(
            () => ApplicationInvocationResultProjector.Project(Application(), null!));
    }

    [Fact]
    public void Project_ShouldValidateFinalOutputBeforeSteps()
    {
        var execution = new WorkflowExecutionResult
        {
            FinalOutput = null!,
            Steps = null!
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ApplicationInvocationResultProjector.Project(Application(), execution));

        Assert.Contains("final output", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Project_ShouldValidateStepsCollectionAfterFinalOutput()
    {
        var execution = new WorkflowExecutionResult
        {
            FinalOutput = "valid",
            Steps = null!
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ApplicationInvocationResultProjector.Project(Application(), execution));

        Assert.Contains("steps collection", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Project_ShouldValidateAndSnapshotStepsInOnePass()
    {
        var first = new StepExecutionResult { StepName = "first", Success = true };
        var execution = new WorkflowExecutionResult
        {
            FinalOutput = "valid",
            Steps = new StepExecutionResult[] { first, null! }
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ApplicationInvocationResultProjector.Project(Application(), execution));

        Assert.Contains("null step", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Legacy_constructor_and_projection_preserve_unknown_metrics()
    {
        var application = Application();
        var legacy = new ApplicationInvocationResult(
            application.Project, application.EntryWorkflow, true, "", []);
        var projected = ApplicationInvocationResultProjector.Project(
            application, new WorkflowExecutionResult { Success = true });

        Assert.Null(legacy.Duration);
        Assert.Null(legacy.Usage);
        Assert.Null(projected.Duration);
        Assert.Null(projected.Usage);
        Assert.Null(legacy.Cost);
        Assert.Null(projected.Cost);
        var metrics = new ApplicationInvocationResult(application.Project, application.EntryWorkflow,
            true, "", [], TimeSpan.Zero, new AIUsage());
        Assert.Null(metrics.Cost);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("free")]
    [InlineData("partial")]
    [InlineData("conflict")]
    public void Projection_preserves_cost_without_reaggregation(string scenario)
    {
        AICost? cost = scenario switch
        {
            "unknown" => null,
            "free" => new AICost(),
            "partial" => new AICost { PromptCost = 0.02m, IsPartial = true },
            _ => new AICost { HasCurrencyConflict = true, IsPartial = true, Currency = string.Empty }
        };
        var execution = new WorkflowExecutionResult
        {
            Success = true,
            Cost = cost,
            Steps = [new StepExecutionResult { StepName = "child", Success = true,
                Cost = new AICost { PromptCost = 0.99m } }]
        };

        var result = ApplicationInvocationResultProjector.Project(Application(), execution);

        Assert.Same(cost, result.Cost);
        Assert.Equal(cost?.TotalCost, result.Cost?.TotalCost);
    }

    private static RealizedApplication Application()
    {
        var project = new AssetReference(
            AssetType.Project,
            AssetId.New(),
            new AssetUrn("urn:pulsestack:project:test"),
            new AssetVersion("1.0.0"));
        var entryWorkflow = new AssetReference(
            AssetType.Workflow,
            AssetId.New(),
            new AssetUrn("urn:pulsestack:workflow:test"),
            new AssetVersion("1.0.0"));
        var constructor = typeof(RealizedApplication).GetConstructors(
            BindingFlags.Instance | BindingFlags.NonPublic).Single();

        return (RealizedApplication)constructor.Invoke(
            [project, entryWorkflow, new Workflow("entry")]);
    }
}
