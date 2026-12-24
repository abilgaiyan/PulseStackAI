using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;

namespace PulseStack.Core.DependencyInjection;

/// <summary>Registers a provider plugin with PulseStack's factory and model catalog.</summary>
public static class ProviderServiceCollectionExtensions
{
    /// <summary>
    /// Registers a provider factory, model catalog source, and optional default chat client.
    /// Use once per provider name; names are unique without regard to case.
    /// </summary>
    public static IServiceCollection AddPulseStackProvider(
        this IServiceCollection services,
        string providerName,
        Func<IServiceProvider, IChatClientFactory> chatClientFactory,
        Func<IServiceProvider, IModelCatalogSource> modelCatalogSource,
        Func<IServiceProvider, IChatClient>? defaultChatClient = null)
        => RegisterProvider(
            services,
            providerName,
            chatClientFactory,
            modelCatalogSource,
            defaultChatClient,
            typeof(ProviderServiceCollectionExtensions),
            allowRepeatedRegistration: false);

    /// <summary>
    /// Registers a provider once, allowing repeated calls from the same registration owner.
    /// Intended for provider packages whose configuration extension can be called repeatedly.
    /// </summary>
    public static IServiceCollection TryAddPulseStackProvider<TRegistrationOwner>(
        this IServiceCollection services,
        string providerName,
        Func<IServiceProvider, IChatClientFactory> chatClientFactory,
        Func<IServiceProvider, IModelCatalogSource> modelCatalogSource,
        Func<IServiceProvider, IChatClient>? defaultChatClient = null)
        => RegisterProvider(
            services,
            providerName,
            chatClientFactory,
            modelCatalogSource,
            defaultChatClient,
            typeof(TRegistrationOwner),
            allowRepeatedRegistration: true);

    private static IServiceCollection RegisterProvider(
        IServiceCollection services,
        string providerName,
        Func<IServiceProvider, IChatClientFactory> chatClientFactory,
        Func<IServiceProvider, IModelCatalogSource> modelCatalogSource,
        Func<IServiceProvider, IChatClient>? defaultChatClient,
        Type registrationOwner,
        bool allowRepeatedRegistration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(chatClientFactory);
        ArgumentNullException.ThrowIfNull(modelCatalogSource);

        var existingRegistration = services.FirstOrDefault(descriptor =>
                descriptor.ServiceType == typeof(ProviderRegistrationMarker) &&
                descriptor.ImplementationInstance is ProviderRegistrationMarker marker &&
                string.Equals(marker.ProviderName, providerName, StringComparison.OrdinalIgnoreCase));
        if (existingRegistration is not null)
        {
            if (allowRepeatedRegistration &&
                existingRegistration.ImplementationInstance is ProviderRegistrationMarker existingMarker &&
                existingMarker.RegistrationOwner == registrationOwner)
                return services;

            throw new InvalidOperationException(
                $"A provider named '{providerName}' is already registered. Provider names must be unique.");
        }

        services.AddSingleton(new ProviderRegistrationMarker(providerName, registrationOwner));
        services.AddSingleton<ChatClientFactoryRegistration>(serviceProvider =>
            new ChatClientFactoryRegistration(
                providerName,
                chatClientFactory(serviceProvider)
                    ?? throw new InvalidOperationException(
                        $"The factory registration for provider '{providerName}' returned null.")));
        services.AddSingleton<IModelCatalogSource>(serviceProvider =>
            modelCatalogSource(serviceProvider)
                ?? throw new InvalidOperationException(
                    $"The model catalog registration for provider '{providerName}' returned null."));

        if (defaultChatClient is not null)
        {
            services.TryAddSingleton<IChatClient>(serviceProvider =>
                defaultChatClient(serviceProvider)
                    ?? throw new InvalidOperationException(
                        $"The default chat client registration for provider '{providerName}' returned null."));
        }

        return services;
    }

    private sealed record ProviderRegistrationMarker(string ProviderName, Type RegistrationOwner);
}
