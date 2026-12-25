namespace PulseStack.Abstractions.Persistence.AIAssets.Documents.Workflows;

public sealed record ValueConditionDocument : WorkflowConditionDocument
{
    public ValueConditionDocument(
        WorkflowValueDocument value,
        string @operator,
        string? operand = null,
        bool ignoreCase = false,
        bool negate = false)
        : base(WorkflowConditionDocumentKind.Value)
    {
        Value = value;
        Operator = @operator;
        Operand = operand;
        IgnoreCase = ignoreCase;
        Negate = negate;
    }

    public WorkflowValueDocument Value { get; }

    /// <summary>Wire name: equals, contains, startsWith or isEmpty.</summary>
    public string Operator { get; }

    public string? Operand { get; }

    public bool IgnoreCase { get; }

    public bool Negate { get; }
}
