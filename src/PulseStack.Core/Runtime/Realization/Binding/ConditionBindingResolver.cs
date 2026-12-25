using PulseStack.Abstractions.Runtime.Realization.Binding;
using PulseStack.Abstractions.Runtime.Realization.Evaluation;
using PulseStack.Core.Runtime.Realization.Evaluation;
using PulseStack.Abstractions.Workflows.Conditions;

namespace PulseStack.Core.Runtime.Realization.Binding;

public sealed class ConditionBindingResolver : IConditionBindingResolver
{
    private readonly ConditionBindingCatalog _catalog;

    private readonly IWorkflowValueEvaluator _valueEvaluator;

    public ConditionBindingResolver(
        ConditionBindingCatalog catalog,
        IWorkflowValueEvaluator? valueEvaluator = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _valueEvaluator = valueEvaluator ?? new WorkflowValueEvaluator();
    }

    public ICondition Resolve(ConditionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return definition switch
        {
            NamedConditionDefinition named => ResolveNamed(named),
            ValueConditionDefinition value => new ValueCondition(value, _valueEvaluator),
            _ => throw new NotSupportedException(
                $"Condition definition '{definition.GetType().Name}' is not supported by realization yet.")
        };
    }

    private ICondition ResolveNamed(NamedConditionDefinition definition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Name);
        return _catalog.ResolveExact(definition.Name);
    }
}
