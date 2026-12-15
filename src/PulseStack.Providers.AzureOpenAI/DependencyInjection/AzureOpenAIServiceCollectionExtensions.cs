using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.AzureOpenAI.Factories;
using PulseStack.Providers.AzureOpenAI.Models;
using PulseStack.Providers.AzureOpenAI.Options;

namespace PulseStack.Providers.AzureOpenAI.DependencyInjection;

public static class AzureOpenAIServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("AzureOpenAI", sp.GetRequiredService<AzureOpenAIChatClientFactory>());

    public static IServiceCollection UseAzureOpenAI(
        this IServiceCollection services,
        string endpoint,
        string apiKey,
        string deployment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(deployment);

        return services.UseAzureOpenAI(options =>
        {
            options.Endpoint = endpoint;
            options.ApiKey = apiKey;
            options.Deployment = deployment;
        });
    }

    /// <summary>Registers AzureOpenAI with application-defined provider options.</summary>
    public static IServiceCollection UseAzureOpenAI(
        this IServiceCollection services,
        Action<AzureOpenAIOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddOptions<AzureOpenAIOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "AzureOpenAI ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "AzureOpenAI Endpoint is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Deployment),
                "AzureOpenAI Deployment is required.");

        services.TryAddSingleton<AzureOpenAIChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<IOptions<AzureOpenAIOptions>>()
                .Value;

            return provider
                .GetRequiredService<AzureOpenAIChatClientFactory>()
                .Create(options.Deployment);
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                AzureOpenAIModelCatalogSource>());

        return services;
    }
}
