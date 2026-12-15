using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;

namespace PulseStack.Core.Testing;

public static class ScriptedProviderExtensions
{
    public const string ProviderName = "Scripted";

    /// <summary>Registers an offline model. The factory must create a fresh client for each realization.</summary>
    public static IServiceCollection UseScriptedModel(this IServiceCollection services,
        string model, Func<ScriptedChatClient> createClient)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(createClient);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(ScriptedModelSource)))
            throw new InvalidOperationException("A scripted model is already registered.");

        var source = new ScriptedModelSource(model);
        services.AddSingleton(source);
        services.AddSingleton<IModelCatalogSource>(source);
        services.AddSingleton(new ChatClientFactoryRegistration(ProviderName,
            new ScriptedFactory(model, createClient)));
        return services;
    }

    private sealed class ScriptedModelSource(string model) : IModelCatalogSource
    {
        public IReadOnlyCollection<ProviderModelDescriptor> GetModels() =>
            [new ProviderModelDescriptor(ProviderName, model)];
    }

    private sealed class ScriptedFactory(string model, Func<ScriptedChatClient> createClient)
        : IChatClientFactory
    {
        public IChatClient Create(string requestedModel)
        {
            if (!string.Equals(model, requestedModel, StringComparison.Ordinal))
                throw new ArgumentException("Unknown scripted model.", nameof(requestedModel));
            return createClient() ?? throw new InvalidOperationException("Scripted client factory returned null.");
        }
    }
}
