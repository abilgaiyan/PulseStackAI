using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Abstractions.Runtime.Costing;

/// <summary>Configures token-based estimation for a model.</summary>
/// <remarks>Configure before building the service provider; not intended for concurrent mutation.</remarks>
public sealed class ModelPricingOptions
{
    private decimal _input;
    private decimal _output;
    private string _currency = "USD";

    public ModelPricingMode Mode { get; private set; } = ModelPricingMode.Automatic;

    public void UseAutomatic() => Mode = ModelPricingMode.Automatic;

    public void Disable() => Mode = ModelPricingMode.Disabled;

    public void UseConfigured(decimal inputPricePerMillionTokens,
        decimal outputPricePerMillionTokens, string currency = "USD")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputPricePerMillionTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputPricePerMillionTokens);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        _input = inputPricePerMillionTokens;
        _output = outputPricePerMillionTokens;
        _currency = currency;
        Mode = ModelPricingMode.Configured;
    }

    /// <summary>Creates configured pricing for the supplied identity, or null in other modes.</summary>
    public ModelPricing? GetConfiguredPricing(string provider, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        return Mode == ModelPricingMode.Configured ? new ModelPricing
        {
            Provider = provider,
            Model = model,
            InputPricePerMillionTokens = _input,
            OutputPricePerMillionTokens = _output,
            Currency = _currency
        } : null;
    }
}
