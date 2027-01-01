using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.Claude.Factories;
using PulseStack.Providers.Claude.Models;
using PulseStack.Providers.Claude.Options;

namespace PulseStack.Providers.Claude.DependencyInjection;

public static class ClaudeServiceCollectionExtensions
{
    public static IServiceCollection UseClaude(
        this IServiceCollection services,
        string apiKey,
        string model = "claude-sonnet-5-5")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        return services.UseClaude(options =>
        {
            options.ApiKey = apiKey;
            options.Model = model;
        });
    }

    public static IServiceCollection UseClaude(
        this IServiceCollection services,
        Action<ClaudeOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.AddOptions<ClaudeOptions>()
            .Configure(configureOptions)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "Claude ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Claude Model is required.")
            .ValidateOnStart();

        RegisterServices(services);

        return services;
    }

    private static void RegisterServices(
        IServiceCollection services)
    {
        services.TryAddPulseStackProvider<ClaudeChatClientFactory>(
            "Claude",
            provider => provider.GetRequiredService<ClaudeChatClientFactory>(),
            provider => provider.GetRequiredService<ClaudeModelCatalogSource>(),
            provider =>
            {
                var options = provider.GetRequiredService<IOptions<ClaudeOptions>>().Value;
                return provider.GetRequiredService<ClaudeChatClientFactory>().Create(options.Model);
            });

        services.TryAddSingleton<ClaudeChatClientFactory>();
        services.TryAddSingleton<ClaudeModelCatalogSource>();
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseClaude(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseClaude(options => configuration.Bind(options));
    }
}
