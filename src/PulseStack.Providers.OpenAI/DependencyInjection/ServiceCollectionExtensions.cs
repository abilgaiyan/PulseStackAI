using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenAI.Factories;
using PulseStack.Providers.OpenAI.Models;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.DependencyInjection;

public static class ServiceCollectionExtensions
{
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

        services.TryAddPulseStackProvider<OpenAIChatClientFactory>(
            "OpenAI",
            provider => provider.GetRequiredService<OpenAIChatClientFactory>(),
            provider => provider.GetRequiredService<OpenAIModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<OpenAIOptions>>().Value;
                return provider.GetRequiredService<OpenAIChatClientFactory>().Create(options.Model);
            });

        services.AddOptions<OpenAIOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "OpenAI ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "OpenAI Model is required.");

        services.TryAddSingleton<OpenAIChatClientFactory>();
        services.TryAddSingleton<OpenAIModelCatalogSource>();

        return services;
    }
}
