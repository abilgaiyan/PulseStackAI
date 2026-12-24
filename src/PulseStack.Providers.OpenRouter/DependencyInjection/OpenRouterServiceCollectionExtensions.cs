using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenRouter.Factories;
using PulseStack.Providers.OpenRouter.Models;
using PulseStack.Providers.OpenRouter.Options;

namespace PulseStack.Providers.OpenRouter.DependencyInjection;

public static class OpenRouterServiceCollectionExtensions
{
    public static IServiceCollection UseOpenRouter(
        this IServiceCollection services,
        string apiKey,
        string model = "deepseek/deepseek-chat-v3-0324")
    {
        ArgumentNullException.ThrowIfNull(services);

        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseOpenRouter(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });
    }

    /// <summary>Registers OpenRouter with application-defined provider options.</summary>
    public static IServiceCollection UseOpenRouter(
        this IServiceCollection services,
        Action<OpenRouterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.TryAddPulseStackProvider<OpenRouterChatClientFactory>(
            "OpenRouter",
            provider => provider.GetRequiredService<OpenRouterChatClientFactory>(),
            provider => provider.GetRequiredService<OpenRouterModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<OpenRouterOptions>>().Value;
                return provider.GetRequiredService<OpenRouterChatClientFactory>().Create(options.Model);
            });

        services.AddOptions<OpenRouterOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "OpenRouter ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "OpenRouter Model is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "OpenRouter Endpoint is required.")
            .ValidateOnStart();

        services.TryAddSingleton<OpenRouterChatClientFactory>();
        services.TryAddSingleton<OpenRouterModelCatalogSource>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportedCostExtractor, OpenRouterReportedCostExtractor>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModelPricingSource, OpenRouterModelPricingSource>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModelPricingPolicy, OpenRouterModelPricingPolicy>());

        return services;
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseOpenRouter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseOpenRouter(options => configuration.Bind(options));
    }
}
