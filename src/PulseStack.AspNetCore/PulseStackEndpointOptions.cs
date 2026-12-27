namespace PulseStack.AspNetCore;

/// <summary>Options for <see cref="PulseStackEndpointRouteBuilderExtensions.MapPulseStackApp"/>.</summary>
public sealed class PulseStackEndpointOptions
{
    /// <summary>
    /// The longest accepted <c>input</c>, in characters. Longer input is rejected with 400 before the
    /// application runs. Defaults to 65536.
    /// </summary>
    public int MaxInputLength { get; set; } = 64 * 1024;
}
