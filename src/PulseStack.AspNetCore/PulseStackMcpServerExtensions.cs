using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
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
    /// Maps the MCP endpoint at <paramref name="pattern"/>. <paramref name="secure"/> is where you protect it,
    /// for example <c>group =&gt; group.RequireAuthorization("McpClients")</c>. Without it, and without
    /// <c>AllowAnonymous()</c> in <c>AddPulseStackMcpServer</c>, mapping fails, so a server is never exposed
    /// unprotected by accident. Browser requests from origins that were not allowed get 403. The host must
    /// call <c>UseAuthentication()</c> and <c>UseAuthorization()</c>.
    /// </summary>
    public static RouteGroupBuilder MapPulseStackMcp(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        Action<RouteGroupBuilder>? secure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);

        var options = endpoints.ServiceProvider.GetService<PulseStackMcpServerOptions>()
            ?? throw new InvalidOperationException("Call services.AddPulseStackMcpServer(...) before MapPulseStackMcp.");

        if (secure is null && !options.AnonymousAllowed)
        {
            throw new InvalidOperationException(
                "The MCP endpoint must be secured. Pass a callback that protects it, for example " +
                "MapPulseStackMcp(\"/mcp\", group => group.RequireAuthorization(\"McpClients\")), " +
                "or call AllowAnonymous() in AddPulseStackMcpServer.");
        }

        // Resolved now so a missing tool or an unsafe one stops the application at startup.
        _ = endpoints.ServiceProvider.GetServices<McpServerTool>().ToArray();

        var group = endpoints.MapGroup(pattern);

        if (options.AnonymousAllowed)
            group.AllowAnonymous();

        secure?.Invoke(group);

        // Runs when the endpoint is built, after the callback: a callback that adds no authorization
        // leaves the endpoint unbuildable, so it cannot serve a single request.
        ((IEndpointConventionBuilder)group).Add(builder =>
        {
            var metadata = builder.Metadata;
            if (!metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
            {
                throw new InvalidOperationException(
                    "The MCP endpoint is not secured: the callback given to MapPulseStackMcp added no authorization. " +
                    "Use group.RequireAuthorization(...).");
            }
        });

        group.AddEndpointFilter(async ValueTask<object?> (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.Headers.Origin.Count > 0)
            {
                var origin = http.Request.Headers.Origin.ToString().TrimEnd('/');
                if (!options.Origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The origin is not allowed.");
            }

            return await next(context).ConfigureAwait(false);
        });

        group.MapMcp();
        return group;
    }
}
