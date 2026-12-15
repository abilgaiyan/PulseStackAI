using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.Groq.Factories;
using PulseStack.Providers.Groq.Models;
using PulseStack.Providers.Groq.Options;

namespace PulseStack.Providers.Groq.DependencyInjection;

public static class GroqServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("Groq", sp.GetRequiredService<GroqChatClientFactory>());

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

        services.AddOptions<GroqOptions>()
            .Configure(configure)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
                "Groq ApiKey is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Groq Model is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint),
                "Groq Endpoint is required.");

        services.TryAddSingleton<GroqChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<IOptions<GroqOptions>>()
                .Value;

            return provider
                .GetRequiredService<GroqChatClientFactory>()
                .Create(options.Model);
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                GroqModelCatalogSource>());

        return services;
    }
}
