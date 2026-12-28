using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
using PulseStack.Core.Tools;

namespace PulseStack.AspNetCore;

/// <summary>Serves chosen tools and applications to MCP clients over HTTP.</summary>
public static class PulseStackMcpServerExtensions
{
    /// <summary>
    /// Declares what the MCP server offers. Call <see cref="MapPulseStackMcp"/> to serve it.
    /// </summary>
    /// <example>
    /// <code>
    /// builder.Services.AddPulseStackMcpServer(mcp => mcp
    ///     .Tools&lt;InvoiceTools&gt;()
    ///     .App("ask_support", "Answers customer support questions."));
    ///
    /// app.MapPulseStackMcp("/mcp").RequireAuthorization("McpClients");
    /// </code>
    /// </example>
    public static IServiceCollection AddPulseStackMcpServer(
        this IServiceCollection services,
        Action<PulseStackMcpServerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        if (services.Any(d => d.ServiceType == typeof(PulseStackMcpServerOptions)))
            throw new InvalidOperationException("AddPulseStackMcpServer was already called.");

        var options = new PulseStackMcpServerOptions();
        configure(options);

        if (options.ToolNames.Count == 0 && options.ToolTypes.Count == 0 && options.Apps.Count == 0)
        {
            throw new InvalidOperationException(
                "The MCP server exposes nothing. Add what it should offer with Tools<T>(), Tool(name) or App(name, description).");
        }

        services.AddSingleton(options);
        services.AddHttpContextAccessor();

        foreach (var type in options.ToolTypes)
        {
            if (!services.Any(d => d.ServiceType == type))
                services.AddPulseStackTools(type);
        }

        services
            .AddMcpServer(server => server.ServerInfo = new Implementation { Name = options.ServerName, Version = "1.0.0" })
            .WithHttpTransport(transport => transport.Stateless = true);

        var names = options.ToolNames
            .Concat(options.ToolTypes.SelectMany(t => ToolServiceCollectionExtensions.DescribeTools(t).Select(d => d.Name)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var name in names)
        {
            services.AddSingleton<McpServerTool>(provider =>
            {
                var tool = provider.GetServices<ITool>().FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"The MCP server is set to expose a tool named '{name}', but no such tool is registered.");

                if (!options.DestructiveAllowed && (tool.Descriptor.IsDestructive || tool.Descriptor.RequiresConfirmation))
                {
                    throw new InvalidOperationException(
                        $"Tool '{name}' changes data or needs confirmation, so it is not exposed over MCP by default. " +
                        "Call AllowDestructiveTools() to expose it, and secure the endpoint accordingly.");
                }

                return McpServerTool.Create(new PulseStackMcpToolFunction(tool));
            });
        }

        foreach (var (name, description) in options.Apps)
        {
            services.AddSingleton<McpServerTool>(_ =>
                McpServerTool.Create(new PulseStackMcpAppFunction(name, description, options.MaxInputLength)));
        }

        return services;
    }

    /// <summary>
    /// Maps the MCP endpoint at <paramref name="pattern"/>. The endpoint refuses every request unless the
    /// returned group is secured with <c>RequireAuthorization(...)</c> (or the server was declared with
    /// <c>AllowAnonymous()</c>), and refuses browser requests from origins that were not allowed. The host
    /// must call <c>UseAuthentication()</c> and <c>UseAuthorization()</c>.
    /// </summary>
    public static RouteGroupBuilder MapPulseStackMcp(this IEndpointRouteBuilder endpoints, string pattern)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);

        var options = endpoints.ServiceProvider.GetService<PulseStackMcpServerOptions>()
            ?? throw new InvalidOperationException("Call services.AddPulseStackMcpServer(...) before MapPulseStackMcp.");

        // Resolved now so a missing tool or an unsafe one stops the application at startup.
        _ = endpoints.ServiceProvider.GetServices<McpServerTool>().ToArray();

        var group = endpoints.MapGroup(pattern);
        group.MapMcp();

        if (options.AnonymousAllowed)
            group.AllowAnonymous();

        // The check wraps each endpoint's delegate after all other conventions have run, so it sees the
        // authorization metadata the host added to the group afterwards.
        group.Finally(builder =>
        {
            if (builder is not RouteEndpointBuilder route || route.RequestDelegate is not { } inner)
                throw new InvalidOperationException("The MCP endpoint could not be protected: it has no request delegate.");

            route.RequestDelegate = async context =>
            {
                if (!await GateAsync(context, options).ConfigureAwait(false))
                    return;

                await inner(context).ConfigureAwait(false);
            };
        });

        return group;
    }

    private static async Task<bool> GateAsync(HttpContext context, PulseStackMcpServerOptions options)
    {
        if (context.Request.Headers.Origin.Count > 0)
        {
            var origin = context.Request.Headers.Origin.ToString().TrimEnd('/');
            if (!options.Origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("The origin is not allowed.").ConfigureAwait(false);
                return false;
            }
        }

        var metadata = context.GetEndpoint()?.Metadata;
        var secured = options.AnonymousAllowed
            || metadata?.GetMetadata<IAuthorizeData>() is not null
            || metadata?.GetMetadata<IAllowAnonymous>() is not null;

        if (!secured)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PulseStack.AspNetCore").LogError(
                "The MCP endpoint was called but is not secured. Call RequireAuthorization(...) on the group returned by MapPulseStackMcp, or AllowAnonymous() in AddPulseStackMcpServer.");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsync("The endpoint is not secured and is disabled.").ConfigureAwait(false);
            return false;
        }

        return true;
    }
}
