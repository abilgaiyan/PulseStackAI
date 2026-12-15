using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Providers.Gemini.Factories;
using PulseStack.Providers.Gemini.Models;
using PulseStack.Providers.Gemini.Options;

namespace PulseStack.Providers.Gemini.DependencyInjection;

public static class GeminiServiceCollectionExtensions
{
    private static readonly Func<IServiceProvider, ChatClientFactoryRegistration> FactoryRegistration =
        sp => new("Gemini", sp.GetRequiredService<GeminiChatClientFactory>());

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
                "Gemini Model is required.");

        RegisterServices(services);

        return services;
    }

    private static void RegisterServices(
        IServiceCollection services)
    {
        services.TryAddSingleton<GeminiChatClientFactory>();

        services.TryAddSingleton<IChatClient>(provider =>
        {
            var options = provider
                .GetRequiredService<Microsoft.Extensions.Options.IOptions<GeminiOptions>>()
                .Value;

            return provider
                .GetRequiredService<GeminiChatClientFactory>()
                .Create(options.Model);
        });

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ChatClientFactoryRegistration) &&
                ReferenceEquals(descriptor.ImplementationFactory, FactoryRegistration)))
            services.AddSingleton(FactoryRegistration);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IModelCatalogSource,
                GeminiModelCatalogSource>());
    }
}
