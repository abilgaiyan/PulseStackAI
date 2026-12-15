namespace PulseStack.Abstractions.Models;

/// <summary>Immutable, optional common generation settings for a model.</summary>
public sealed record ModelExecutionSettings
{
    public ModelExecutionSettings(float? temperature = null, int? maxOutputTokens = null)
    {
        if (temperature is float value && (!float.IsFinite(value) || value < 0))
            throw new ArgumentOutOfRangeException(nameof(temperature));

        if (maxOutputTokens is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));

        Temperature = temperature;
        MaxOutputTokens = maxOutputTokens;
    }

    public float? Temperature { get; }

    public int? MaxOutputTokens { get; }
}
