using System.Text.Json.Nodes;

namespace PulseStack.Mcp;

/// <summary>A tool offered by an MCP server.</summary>
/// <param name="Name">The tool's name on the server.</param>
/// <param name="Description">What the tool does, as the server describes it.</param>
/// <param name="InputSchema">The JSON Schema of its input, when the server gives one.</param>
/// <param name="ReadOnly">The server's hint that the tool changes nothing, or null when it gives none.</param>
/// <param name="Destructive">The server's hint that the tool can destroy data, or null when it gives none.</param>
public sealed record McpToolInfo(
    string Name,
    string Description,
    JsonObject? InputSchema,
    bool? ReadOnly = null,
    bool? Destructive = null);

/// <summary>The outcome of one tool call.</summary>
/// <param name="IsError">True when the server reported the call as failed.</param>
/// <param name="Text">The text the server returned.</param>
public sealed record McpCallResult(bool IsError, string Text);

/// <summary>
/// The two things the framework needs from an MCP server. The default implementation uses the official
/// SDK over stdio or HTTP; this seam lets other transports, and tests, stand in for a server.
/// </summary>
public interface IMcpServerClient : IAsyncDisposable
{
    /// <summary>Lists the tools the server offers.</summary>
    Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken cancellationToken = default);

    /// <summary>Calls a tool with JSON arguments.</summary>
    Task<McpCallResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default);
}
