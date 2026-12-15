namespace PulseStack.Abstractions.Models;

/// <summary>Resolves application-defined model names independently of provider discovery.</summary>
public interface INamedModelCatalog
{
    IReadOnlyCollection<NamedModelRegistration> GetModels();

    NamedModelRegistration Resolve(string name);
}
