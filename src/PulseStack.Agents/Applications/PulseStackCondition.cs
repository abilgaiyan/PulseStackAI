using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Conditions;
using PulseStack.Abstractions.Workflows.Values;

namespace PulseStack.Agents.Applications;

/// <summary>
/// A declarative test on the text produced so far, used by <see cref="PulseStackAppBuilder.If"/>.
/// By default it reads the output of the previous step; use <see cref="OnStep"/> to read a named
/// earlier step instead. Comparison is case-sensitive unless <see cref="IgnoreCase"/> is called.
/// </summary>
public sealed class PulseStackCondition
{
    private readonly ValueConditionOperator _operator;
    private readonly string? _operand;
    private bool _ignoreCase;
    private bool _negate;
    private string? _stepName;

    private PulseStackCondition(ValueConditionOperator op, string? operand)
    {
        _operator = op;
        _operand = operand;
    }

    /// <summary>True when the output equals <paramref name="text"/>.</summary>
    public static PulseStackCondition OutputEquals(string text) => Create(ValueConditionOperator.Equals, text);

    /// <summary>True when the output contains <paramref name="text"/>.</summary>
    public static PulseStackCondition OutputContains(string text) => Create(ValueConditionOperator.Contains, text);

    /// <summary>True when the output starts with <paramref name="text"/>.</summary>
    public static PulseStackCondition OutputStartsWith(string text) => Create(ValueConditionOperator.StartsWith, text);

    /// <summary>True when the output is empty or whitespace.</summary>
    public static PulseStackCondition OutputIsEmpty() => new(ValueConditionOperator.IsEmpty, null);

    /// <summary>Ignores letter case when comparing.</summary>
    public PulseStackCondition IgnoreCase()
    {
        _ignoreCase = true;
        return this;
    }

    /// <summary>Inverts the test.</summary>
    public PulseStackCondition Not()
    {
        _negate = !_negate;
        return this;
    }

    /// <summary>Tests the output of the named earlier step (a Parallel step name) instead of the previous output.</summary>
    public PulseStackCondition OnStep(string stepName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);

        _stepName = stepName;
        return this;
    }

    internal string? StepName => _stepName;

    internal ConditionDefinition ToDefinition() => new ValueConditionDefinition
    {
        Value = _stepName is null
            ? new CurrentOutputValueDefinition()
            : new ContextItemValueDefinition { Key = StepOutputKeys.For(_stepName) },
        Operator = _operator,
        Operand = _operand,
        IgnoreCase = _ignoreCase,
        Negate = _negate
    };

    private static PulseStackCondition Create(ValueConditionOperator op, string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new PulseStackCondition(op, text);
    }
}
