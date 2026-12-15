using PulseStack.Abstractions.Models;

namespace PulseStack.Core.Models;

public sealed class NamedModelCatalog : INamedModelCatalog
{
    private readonly Dictionary<string, NamedModelRegistration> _models =
        new(StringComparer.OrdinalIgnoreCase);

    public NamedModelCatalog(IEnumerable<NamedModelRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        foreach (var registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            if (!_models.TryAdd(registration.Name, registration))
                throw new ArgumentException(
                    $"Named model '{registration.Name}' is already registered.",
                    nameof(registrations));
        }
    }

    public IReadOnlyCollection<NamedModelRegistration> GetModels()
        => _models.Values.ToArray();

    public NamedModelRegistration Resolve(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _models.TryGetValue(name, out var registration)
            ? registration
            : throw new InvalidOperationException($"Named model '{name}' is not registered.");
    }
}
