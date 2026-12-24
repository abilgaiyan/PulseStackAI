using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.Groq.Factories;
using PulseStack.Providers.Groq.Models;
using PulseStack.Providers.Groq.Options;

namespace PulseStack.Providers.Groq.DependencyInjection;

public static class GroqServiceCollectionExtensions
{
    public static IServiceCollection UseGroq(
        this IServiceCollection services,
        string apiKey,
        string model = "llama-3.3-70b-versatile")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseGroq(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });
    }

    /// <summary>Registers Groq with application-defined provider options.</summary>
    public static IServiceCollection UseGroq(
        this IServiceCollection services,
        Action<GroqOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.TryAddPulseStackProvider<GroqChatClientFactory>(
            "Groq",
            provider => provider.GetRequiredService<GroqChatClientFactory>(),
            provider => provider.GetRequiredService<GroqModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<GroqOptions>>().Value;
                return provider.GetRequiredService<GroqChatClientFactory>().Create(options.Model);
            });

        services.AddOptions<GroqOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "Groq ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Groq Model is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "Groq Endpoint is required.")
            .ValidateOnStart();

        services.TryAddSingleton<GroqChatClientFactory>();
        services.TryAddSingleton<GroqModelCatalogSource>();

        return services;
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseGroq(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseGroq(options => configuration.Bind(options));
    }
}
