using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.AzureOpenAI.Factories;
using PulseStack.Providers.AzureOpenAI.Models;
using PulseStack.Providers.AzureOpenAI.Options;

namespace PulseStack.Providers.AzureOpenAI.DependencyInjection;

public static class AzureOpenAIServiceCollectionExtensions
{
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

        services.TryAddPulseStackProvider<AzureOpenAIChatClientFactory>(
            "AzureOpenAI",
            provider => provider.GetRequiredService<AzureOpenAIChatClientFactory>(),
            provider => provider.GetRequiredService<AzureOpenAIModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<AzureOpenAIOptions>>().Value;
                return provider.GetRequiredService<AzureOpenAIChatClientFactory>().Create(options.Deployment);
            });

        services.AddOptions<AzureOpenAIOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "AzureOpenAI ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "AzureOpenAI Endpoint is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Deployment),
                "AzureOpenAI Deployment is required.");

        services.TryAddSingleton<AzureOpenAIChatClientFactory>();
        services.TryAddSingleton<AzureOpenAIModelCatalogSource>();

        return services;
    }
}
