namespace PulseStack.Abstractions.Models;

/// <summary>Optional named registrations supplied by a model catalog source.</summary>
public interface INamedModelSource
{
    IReadOnlyCollection<NamedModelRegistration> GetNamedModels();
}
