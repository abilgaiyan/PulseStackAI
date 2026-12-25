using System.Globalization;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Realization.Evaluation;
using PulseStack.Abstractions.Workflows.Conditions;

namespace PulseStack.Core.Runtime.Realization.Binding;

/// <summary>
/// Runtime form of <see cref="ValueConditionDefinition"/>: compares a workflow value
/// with an operand as strings (invariant culture, null treated as empty).
/// </summary>
internal sealed class ValueCondition : ICondition
{
    private readonly ValueConditionDefinition _definition;
    private readonly IWorkflowValueEvaluator _evaluator;

    public ValueCondition(ValueConditionDefinition definition, IWorkflowValueEvaluator evaluator)
    {
        _definition = definition;
        _evaluator = evaluator;
    }

    public string Name => $"value:{_definition.Operator}";

    public ValueTask<bool> EvaluateAsync(PipelineContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var left = Convert.ToString(_evaluator.Evaluate(_definition.Value, context), CultureInfo.InvariantCulture) ?? string.Empty;
        var right = _definition.Operand ?? string.Empty;
        var comparison = _definition.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        var result = _definition.Operator switch
        {
            ValueConditionOperator.Equals => string.Equals(left, right, comparison),
            ValueConditionOperator.Contains => left.Contains(right, comparison),
            ValueConditionOperator.StartsWith => left.StartsWith(right, comparison),
            ValueConditionOperator.IsEmpty => string.IsNullOrWhiteSpace(left),
            _ => throw new NotSupportedException($"Value condition operator '{_definition.Operator}' is not supported.")
        };

        return ValueTask.FromResult(result != _definition.Negate);
    }
}
