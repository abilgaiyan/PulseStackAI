namespace PulseStack.Abstractions.Runtime.Application;

/// <summary>
/// Thrown by streaming operations when the application could not be loaded or realized,
/// so no workflow ran. <see cref="Outcome"/> holds the same terminal outcome that
/// <see cref="IApplicationOperation.ExecuteAsync"/> would have returned.
/// </summary>
public sealed class ApplicationOperationException : InvalidOperationException
{
    public ApplicationOperationException(string message, ApplicationOperationResult outcome)
        : base(message)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        Outcome = outcome;
    }

    public ApplicationOperationResult Outcome { get; }
}
