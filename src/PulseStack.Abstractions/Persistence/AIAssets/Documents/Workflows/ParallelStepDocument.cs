namespace PulseStack.Abstractions.Persistence.AIAssets.Documents.Workflows;

public sealed record ParallelStepDocument : WorkflowStepDocument
{
    private readonly StructuralReadOnlyList<WorkflowStepDocument> steps;

    public ParallelStepDocument(
        string stepId,
        string name,
        IEnumerable<WorkflowStepDocument>? steps = null,
        bool labelOutputs = false)
        : base(WorkflowStepDocumentKind.Parallel, stepId)
    {
        Name = name;
        LabelOutputs = labelOutputs;
        this.steps = new StructuralReadOnlyList<WorkflowStepDocument>(steps);
    }

    public string Name { get; }

    /// <summary>Optional; false when absent. Only written to canonical JSON when true.</summary>
    public bool LabelOutputs { get; }

    public IReadOnlyList<WorkflowStepDocument> Steps => steps;
}
