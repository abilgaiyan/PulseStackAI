using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Agents.Runtime.Composition;

internal static class StepOutputRecorder
{
    // Set inside a parallel branch. Branches share one PipelineContext and run
    // concurrently, and its Items dictionary is not thread-safe, so steps nested
    // inside a branch do not record. The parallel executor records each direct
    // branch result itself, after all branches have finished.
    private static readonly AsyncLocal<bool> InParallelBranch = new();

    public static void EnterParallelBranch() => InParallelBranch.Value = true;

    /// <summary>Stores a successful step's output under <see cref="StepOutputKeys.For"/>.</summary>
    /// <remarks>Does nothing inside a parallel branch; see <see cref="EnterParallelBranch"/>.</remarks>
    public static void Record(
        PipelineContext context,
        StepExecutionResult result)
    {
        if (InParallelBranch.Value ||
            !result.Success ||
            result.IsSkipped ||
            result.Output is null ||
            string.IsNullOrWhiteSpace(result.StepName))
        {
            return;
        }

        context.Items[StepOutputKeys.For(result.StepName)] = result.Output;
    }
}
