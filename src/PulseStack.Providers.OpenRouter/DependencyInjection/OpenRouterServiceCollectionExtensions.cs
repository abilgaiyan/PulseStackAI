using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenAI;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Providers.OpenRouter.Factories;
using PulseStack.Providers.OpenRouter.Models;
using PulseStack.Providers.OpenRouter.Options;

namespace PulseStack.Providers.OpenRouter.DependencyInjection;

public static class OpenRouterServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("OpenRouter", sp.GetRequiredService<OpenRouterChatClientFactory>());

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

        services.AddOptions<OpenRouterOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "OpenRouter ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "OpenRouter Model is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "OpenRouter Endpoint is required.");

        services.TryAddSingleton<OpenRouterChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<IOptions<OpenRouterOptions>>()
                .Value;

            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = new Uri(options.Endpoint)
            };

            var client = new OpenAIClient(
                new System.ClientModel.ApiKeyCredential(
                    options.ApiKey),
                clientOptions);

            return client
                .GetChatClient(options.Model)
                .AsIChatClient();
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                OpenRouterModelCatalogSource>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportedCostExtractor, OpenRouterReportedCostExtractor>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModelPricingSource, OpenRouterModelPricingSource>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModelPricingPolicy, OpenRouterModelPricingPolicy>());

        return services;
    }
}
