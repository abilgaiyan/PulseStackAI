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
    public static IServiceCollection UseOpenRouter(
        this IServiceCollection services,
        string apiKey,
        string model = "deepseek/deepseek-chat-v3-0324")
    {
        ArgumentNullException.ThrowIfNull(services);

        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        services.Configure<OpenRouterOptions>(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });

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

        services.AddSingleton<ChatClientFactoryRegistration>(sp =>
            new ChatClientFactoryRegistration(
                "OpenRouter",
                sp.GetRequiredService<OpenRouterChatClientFactory>()));

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                OpenRouterModelCatalogSource>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportedCostExtractor, OpenRouterReportedCostExtractor>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModelPricingSource, OpenRouterModelPricingSource>());

        return services;
    }
}
