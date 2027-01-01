using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.Gemini.Factories;
using PulseStack.Providers.Gemini.Models;
using PulseStack.Providers.Gemini.Options;

namespace PulseStack.Providers.Gemini.DependencyInjection;

public static class GeminiServiceCollectionExtensions
{
    public static IServiceCollection UseGemini(
        this IServiceCollection services,
        string apiKey,
        string model = "gemini-2.0-flash")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseGemini(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });
    }

    public static IServiceCollection UseGemini(
        this IServiceCollection services,
        Action<GeminiOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.AddOptions<GeminiOptions>()
            .Configure(configureOptions)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "Gemini ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Gemini Model is required.")
            .ValidateOnStart();

        RegisterServices(services);

        return services;
    }

    private static void RegisterServices(
        IServiceCollection services)
    {
        services.TryAddPulseStackProvider<GeminiChatClientFactory>(
            "Gemini",
            provider => provider.GetRequiredService<GeminiChatClientFactory>(),
            provider => provider.GetRequiredService<GeminiModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<GeminiOptions>>().Value;
                return provider.GetRequiredService<GeminiChatClientFactory>().Create(options.Model);
            });

        services.TryAddSingleton<GeminiChatClientFactory>();
        services.TryAddSingleton<GeminiModelCatalogSource>();

        if (!services.Any(d => d.ServiceType == typeof(GeminiEmbeddingGeneratorFactory)))
        {
            services.AddSingleton<GeminiEmbeddingGeneratorFactory>();
            services.AddSingleton(provider => new EmbeddingGeneratorFactoryRegistration(
                "Gemini", provider.GetRequiredService<GeminiEmbeddingGeneratorFactory>()));
        }
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseGemini(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseGemini(options => configuration.Bind(options));
    }
}
