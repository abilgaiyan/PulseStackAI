using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace PulseStack.Core.Resilience;

public static class ResilienceServiceCollectionExtensions
{
    public static IServiceCollection AddPulseStackResilience(
        this IServiceCollection services)
    {
        // The "PulseStack" client is used by built-in tools that fetch caller-influenced URLs.
        // The connect guard rejects private and reserved addresses at connection time, which
        // also covers DNS rebinding and redirects to internal hosts.
        services.AddHttpClient("PulseStack")
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                ConnectCallback = PublicNetworkConnectGuard.ConnectAsync,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            })
            .AddStandardResilienceHandler();

        return services;
    }
}
