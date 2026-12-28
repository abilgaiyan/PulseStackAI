using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;

namespace PulseStack.Mcp;

/// <summary>Uses tools from MCP servers in an application declared with <c>AddPulseStackApp</c>.</summary>
public static class PulseStackMcpExtensions
{
    /// <summary>
    /// Declares an MCP server that agents can take tools from with <c>agent.McpTools(name, ...)</c>. The
    /// server is contacted the first time an agent needs one of its tools.
    /// </summary>
    /// <example>
    /// <code>
    /// services.AddPulseStackApp("Files", app => app
    ///     .McpServer("files", s => s.Stdio("npx", "-y", "@modelcontextprotocol/server-filesystem", "/data"))
    ///     .Agent("Reader", agent => agent
    ///         .Model("OpenAI", "gpt-4o-mini")
    ///         .Instructions("Answer questions about the files.")
    ///         .McpTools("files", "read_file", "list_directory"))
    ///     .Run("Reader"));
    /// </code>
    /// </example>
    public static PulseStackAppBuilder McpServer(
        this PulseStackAppBuilder app,
        string name,
        Action<PulseStackMcpServerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new PulseStackMcpServerBuilder(name);
        configure(options);
        options.Validate();

        return app.ConfigureServices((services, declared) =>
        {
            if (services.Any(d => d.ServiceType == typeof(McpServerRegistration) &&
                                  d.ImplementationInstance is McpServerRegistration existing &&
                                  string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"MCP server '{name}' is declared more than once.");
            }

            services.AddSingleton(new McpServerRegistration(name, options));
            services.TryAddSingleton<McpServerConnections>();

            var category = McpNames.Category(name);
            foreach (var tool in declared.Where(t => string.Equals(t.Category, category, StringComparison.Ordinal)))
            {
                var serverTool = tool.Description;
                services.AddSingleton<ITool>(provider => CreateTool(provider, name, tool.Name, serverTool));
            }
        });
    }

    /// <summary>
    /// Gives the agent the named tools of an MCP server declared with <c>app.McpServer(...)</c>. Only the
    /// tools you list are offered, so a server's other tools stay out of reach of the model. The model sees
    /// each tool as <c>{server}_{tool}</c>.
    /// </summary>
    /// <remarks>
    /// Tools the server does not mark read-only are described as destructive and as requiring confirmation.
    /// That is metadata for your <c>IToolAuthorizationService</c>; the default one does not prompt.
    /// </remarks>
    public static PulseStackAgentBuilder McpTools(this PulseStackAgentBuilder agent, string server, params string[] tools)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentNullException.ThrowIfNull(tools);

        if (tools.Length == 0)
            throw new ArgumentException($"List the tools of MCP server '{server}' the agent may use.", nameof(tools));

        foreach (var tool in tools)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tool);

            // The description carries the server's own tool name until the server is contacted.
            agent.ExternalTool(McpNames.ToolName(server, tool), tool, McpNames.Category(server));
        }

        return agent;
    }

    private static ITool CreateTool(IServiceProvider provider, string server, string name, string serverTool)
    {
        var connection = provider.GetRequiredService<McpServerConnections>().Get(server, provider);

        // Tool descriptions and schemas come from the server, so the first use connects. Task.Run keeps
        // this independent of any synchronization context.
        var tools = Task.Run(() => connection.GetToolsAsync(CancellationToken.None)).GetAwaiter().GetResult();
        var info = tools.FirstOrDefault(t => string.Equals(t.Name, serverTool, StringComparison.Ordinal));

        if (info is null)
        {
            throw new InvalidOperationException(
                $"MCP server '{server}' has no tool named '{serverTool}'. " +
                $"It offers: {(tools.Count == 0 ? "no tools" : string.Join(", ", tools.Select(t => t.Name)))}.");
        }

        return new McpTool(name, server, info, connection);
    }
}
