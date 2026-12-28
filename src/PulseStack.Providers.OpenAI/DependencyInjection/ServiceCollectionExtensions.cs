using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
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
                "OpenAI Model is required.")
            .ValidateOnStart();

        if (!services.Any(d => d.ServiceType == typeof(OpenAIEmbeddingGeneratorFactory)))
        {
            services.AddSingleton<OpenAIEmbeddingGeneratorFactory>();
            services.AddSingleton(provider => new EmbeddingGeneratorFactoryRegistration(
                "OpenAI", provider.GetRequiredService<OpenAIEmbeddingGeneratorFactory>()));
        }

        services.TryAddSingleton<OpenAIChatClientFactory>();
        services.TryAddSingleton<OpenAIModelCatalogSource>();

        return services;
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseOpenAI(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseOpenAI(options => configuration.Bind(options));
    }
}
