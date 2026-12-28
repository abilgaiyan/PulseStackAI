using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.Ollama.Factories;
using PulseStack.Providers.Ollama.Models;
using PulseStack.Providers.Ollama.Options;

namespace PulseStack.Providers.Ollama.DependencyInjection;

public static class OllamaServiceCollectionExtensions
{
    public static IServiceCollection UseOllama(
        this IServiceCollection services,
        string endpoint,
        string model,
        string? apiKey = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseOllama(options =>
        {
            options.Endpoint = endpoint;
            options.Model = model;
            options.ApiKey = apiKey ?? string.Empty;
        });
    }

    /// <summary>Registers Ollama with application-defined provider options.</summary>
    public static IServiceCollection UseOllama(
        this IServiceCollection services,
        Action<OllamaOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.TryAddPulseStackProvider<OllamaChatClientFactory>(
            "Ollama",
            provider => provider.GetRequiredService<OllamaChatClientFactory>(),
            provider => provider.GetRequiredService<OllamaModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<OllamaOptions>>().Value;
                return provider.GetRequiredService<OllamaChatClientFactory>().Create(options.Model);
            });

        services.AddOptions<OllamaOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "Ollama Endpoint is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Ollama Model is required.")
            .ValidateOnStart();

        if (!services.Any(d => d.ServiceType == typeof(OllamaEmbeddingGeneratorFactory)))
        {
            services.AddSingleton<OllamaEmbeddingGeneratorFactory>();
            services.AddSingleton(provider => new EmbeddingGeneratorFactoryRegistration(
                "Ollama", provider.GetRequiredService<OllamaEmbeddingGeneratorFactory>()));
        }

        services.AddHttpClient();
        services.TryAddSingleton<OllamaChatClientFactory>();
        services.TryAddSingleton<OllamaModelCatalogSource>();

        return services;
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseOllama(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseOllama(options => configuration.Bind(options));
    }
}
