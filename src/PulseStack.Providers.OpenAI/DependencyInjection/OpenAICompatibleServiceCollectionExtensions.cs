using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.OpenAI.Factories;
using PulseStack.Providers.OpenAI.Models;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.DependencyInjection;

public static class OpenAICompatibleServiceCollectionExtensions
{
    /// <summary>
    /// Registers a provider for any service that speaks the OpenAI chat completions protocol.
    /// Call it once per endpoint with a unique <paramref name="providerName"/>; that name is
    /// the provider id used in model assets and named models.
    /// </summary>
    /// <example>
    /// <code>
    /// services.UseOpenAICompatible("LMStudio", o =>
    /// {
    ///     o.Endpoint = "http://localhost:1234/v1";
    ///     o.Model = "qwen2.5-7b-instruct";
    /// });
    /// </code>
    /// </example>
    public static IServiceCollection UseOpenAICompatible(
        this IServiceCollection services,
        string providerName,
        Action<OpenAICompatibleOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(configure);

        if (services.Any(d => d.ServiceType == typeof(OpenAIProviderRegistrationMarker) &&
                              d.ImplementationInstance is OpenAIProviderRegistrationMarker marker &&
                              string.Equals(marker.ProviderName, providerName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"A provider named '{providerName}' is already registered. Provider names must be unique.");
        }

        services.AddSingleton(new OpenAIProviderRegistrationMarker(providerName, IsCompatible: true));

        services.AddOptions<OpenAICompatibleOptions>(providerName)
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint) &&
                                 Uri.TryCreate(options.Endpoint, UriKind.Absolute, out _),
                $"{providerName} Endpoint must be an absolute URL.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                $"{providerName} Model is required.");

        services.AddSingleton(sp => new ChatClientFactoryRegistration(
            providerName,
            new OpenAICompatibleChatClientFactory(
                providerName,
                sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>())));

        services.AddSingleton<IModelCatalogSource>(sp => new OpenAICompatibleModelCatalogSource(
            providerName,
            sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>()));

        // Like the other providers, the first registered provider supplies the default IChatClient.
        services.TryAddSingleton<IChatClient>(sp =>
        {
            var options = sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>().Get(providerName);
            return new OpenAICompatibleChatClientFactory(
                    providerName,
                    sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>())
                .Create(options.Model);
        });

        return services;
    }
}

internal sealed record OpenAIProviderRegistrationMarker(string ProviderName, bool IsCompatible);
