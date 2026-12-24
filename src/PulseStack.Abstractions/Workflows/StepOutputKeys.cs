namespace PulseStack.Abstractions.Workflows;

/// <summary>
/// Context item keys under which the runtime records the output of each completed step.
/// </summary>
/// <remarks>
/// After a step succeeds, its output is stored in the pipeline context under
/// <c>step:{name}:output</c>, where the name is the agent name for a Run step and the
/// authored name for composite steps. Later steps can read it, for example with a
/// <c>ContextItemValueDefinition</c> whose key is <c>StepOutputKeys.For("Researcher")</c>.
/// Failed and skipped steps record nothing. If several steps share a name, or a step runs
/// repeatedly (a loop or retry), the most recent output wins. Inside a Parallel step only the
/// direct branches are recorded, after every branch has finished; steps nested deeper inside a
/// branch are not.
/// </remarks>
public static class StepOutputKeys
{
    public static string For(string stepName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);

        return $"step:{stepName}:output";
    }
}
