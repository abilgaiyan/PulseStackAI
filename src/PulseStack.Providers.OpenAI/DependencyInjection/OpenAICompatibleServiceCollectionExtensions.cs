using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Embeddings;
using PulseStack.Core.DependencyInjection;
using PulseStack.Providers.OpenAI.Factories;
using PulseStack.Providers.OpenAI.Models;
using PulseStack.Providers.OpenAI.Options;

namespace PulseStack.Providers.OpenAI.DependencyInjection;

public static class OpenAICompatibleServiceCollectionExtensions
{
    /// <summary>
    /// Registers a provider for any service that speaks the OpenAI chat completions protocol.
    /// Call it once per endpoint with a unique <paramref name="providerName"/>; that name is
    /// the provider id used in model assets and named models.
    /// </summary>
    /// <example>
    /// <code>
    /// services.UseOpenAICompatible("LMStudio", o =>
    /// {
    ///     o.Endpoint = "http://localhost:1234/v1";
    ///     o.Model = "qwen2.5-7b-instruct";
    /// });
    /// </code>
    /// </example>
    public static IServiceCollection UseOpenAICompatible(
        this IServiceCollection services,
        string providerName,
        Action<OpenAICompatibleOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(configure);

        // Like the other providers, the first registered provider supplies the default IChatClient.
        services.AddPulseStackProvider(
            providerName,
            sp => new OpenAICompatibleChatClientFactory(
                providerName,
                sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>()),
            sp => new OpenAICompatibleModelCatalogSource(
                providerName,
                sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>()),
            sp =>
            {
                var options = sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>().Get(providerName);
                return new OpenAICompatibleChatClientFactory(
                    providerName,
                    sp.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>())
                    .Create(options.Model);
            });

        services.AddSingleton(provider => new EmbeddingGeneratorFactoryRegistration(
            providerName,
            new OpenAICompatibleEmbeddingGeneratorFactory(
                providerName,
                provider.GetRequiredService<IOptionsMonitor<OpenAICompatibleOptions>>())));

        services.AddOptions<OpenAICompatibleOptions>(providerName)
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint) &&
                                 Uri.TryCreate(options.Endpoint, UriKind.Absolute, out _),
                $"{providerName} Endpoint must be an absolute URL.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                $"{providerName} Model is required.")
            .ValidateOnStart();

        return services;
    }

    /// <summary>
    /// Registers the provider from a configuration section, for example
    /// <c>configuration.GetSection("PulseStack:Providers:...")</c>. Property names match the options type.
    /// </summary>
    public static IServiceCollection UseOpenAICompatible(
        this IServiceCollection services,
        string providerName,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.UseOpenAICompatible(providerName, options => configuration.Bind(options));
    }
}
