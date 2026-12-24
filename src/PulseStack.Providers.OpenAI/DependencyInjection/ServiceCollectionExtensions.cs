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

public static class ServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("OpenAI", sp.GetRequiredService<OpenAIChatClientFactory>());

    public static IServiceCollection UseOpenAI(
        this IServiceCollection services,
        string apiKey,
        string model = "gpt-4o-mini")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseOpenAI(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });
    }

    /// <summary>Registers OpenAI with application-defined provider options.</summary>
    public static IServiceCollection UseOpenAI(
        this IServiceCollection services,
        Action<OpenAIOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        if (services.Any(d => d.ServiceType == typeof(OpenAIProviderRegistrationMarker) &&
                              d.ImplementationInstance is OpenAIProviderRegistrationMarker marker &&
                              marker.IsCompatible &&
                              string.Equals(marker.ProviderName, "OpenAI", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                "A provider named 'OpenAI' is already registered. Provider names must be unique.");
        }

        if (!services.Any(d => d.ServiceType == typeof(OpenAIProviderRegistrationMarker) &&
                               d.ImplementationInstance is OpenAIProviderRegistrationMarker marker &&
                               !marker.IsCompatible))
        {
            services.AddSingleton(new OpenAIProviderRegistrationMarker("OpenAI", IsCompatible: false));
        }

        services.AddOptions<OpenAIOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "OpenAI ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "OpenAI Model is required.");

        services.TryAddSingleton<OpenAIChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<IOptions<OpenAIOptions>>()
                .Value;

            return provider
                .GetRequiredService<OpenAIChatClientFactory>()
                .Create(options.Model);
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                OpenAIModelCatalogSource>());

        return services;
    }
}
