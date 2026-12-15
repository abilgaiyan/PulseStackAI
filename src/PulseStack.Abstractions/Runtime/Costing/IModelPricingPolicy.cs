namespace PulseStack.Abstractions.Runtime.Costing;

/// <summary>Supplies estimation configuration for a provider and model identity.</summary>
public interface IModelPricingPolicy
{
    /// <summary>Returns null for identities not governed by this policy.</summary>
    ModelPricingOptions? GetOptions(string provider, string model);
}
