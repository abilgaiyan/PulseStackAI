namespace PulseStack.Abstractions.Runtime.Costing;

/// <summary>Controls model cost estimation, not provider-reported monetary evidence.</summary>
public enum ModelPricingMode
{
    Automatic = 0,
    Configured = 1,
    Disabled = 2
}
