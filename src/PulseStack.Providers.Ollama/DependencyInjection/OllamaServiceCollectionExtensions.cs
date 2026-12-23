using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.Ollama.Factories;
using PulseStack.Providers.Ollama.Models;
using PulseStack.Providers.Ollama.Options;

namespace PulseStack.Providers.Ollama.DependencyInjection;

public static class OllamaServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("Ollama", sp.GetRequiredService<OllamaChatClientFactory>());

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

        services.AddOptions<OllamaOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "Ollama Endpoint is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Ollama Model is required.");

        services.AddHttpClient();
        services.TryAddSingleton<OllamaChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<IOptions<OllamaOptions>>()
                .Value;

            return provider
                .GetRequiredService<OllamaChatClientFactory>()
                .Create(options.Model);
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                OllamaModelCatalogSource>());

        return services;
    }
}
