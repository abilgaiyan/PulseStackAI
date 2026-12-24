namespace PulseStack.Abstractions.Tools;

/// <summary>
/// Marks a public method as a PulseStack tool. Register the declaring class with
/// <c>services.AddPulseStackTools&lt;T&gt;()</c>.
/// </summary>
/// <remarks>
/// Supported signatures: one input parameter (a record or class that the model fills in as JSON),
/// optionally followed by a <see cref="CancellationToken"/>; returning <c>T</c>, <c>Task&lt;T&gt;</c>
/// or <c>ValueTask&lt;T&gt;</c>. The tool name defaults to the method name without an
/// <c>Async</c> suffix.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ToolAttribute : Attribute
{
    public ToolAttribute(string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        Description = description;
    }

    /// <summary>What the tool does. Shown to the model.</summary>
    public string Description { get; }

    /// <summary>Tool name. Defaults to the method name without an <c>Async</c> suffix.</summary>
    public string? Name { get; set; }

    public string Category { get; set; } = "Custom";

    public ToolActionType ActionType { get; set; } = ToolActionType.Read;

    /// <summary>
    /// Sets confirmation metadata on the tool descriptor. Applications must enforce this through
    /// their <c>IToolAuthorizationService</c>; the default authorization service does not prompt
    /// for or require confirmation.
    /// </summary>
    public bool RequiresConfirmation { get; set; }

    public string[] Tags { get; set; } = [];
}
