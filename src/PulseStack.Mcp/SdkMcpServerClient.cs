using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PulseStack.Mcp;

/// <summary>Reaches an MCP server with the official SDK, connecting the first time it is used.</summary>
internal sealed class SdkMcpServerClient : IMcpServerClient
{
    private readonly PulseStackMcpServerBuilder _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private McpClient? _client;

    internal SdkMcpServerClient(PulseStackMcpServerBuilder options) => _options = options;

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        var client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        return tools
            .Select(tool => new McpToolInfo(
                tool.Name,
                tool.Description ?? string.Empty,
                JsonNode.Parse(tool.JsonSchema.GetRawText()) as JsonObject,
                tool.ProtocolTool.Annotations?.ReadOnlyHint,
                tool.ProtocolTool.Annotations?.DestructiveHint))
            .ToArray();
    }

    public async Task<McpCallResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default)
    {
        var client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var result = await client.CallToolAsync(toolName, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);

        var text = new StringBuilder();
        foreach (var block in result.Content)
        {
            if (text.Length > 0)
                text.Append('\n');

            text.Append(block is TextContentBlock textBlock ? textBlock.Text : $"[{block.GetType().Name} omitted]");
        }

        return new McpCallResult(result.IsError == true, text.ToString());
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
            await _client.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<McpClient> ConnectAsync(CancellationToken cancellationToken)
    {
        if (_client is not null)
            return _client;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _client ??= await McpClient.CreateAsync(CreateTransport(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private IClientTransport CreateTransport()
    {
        if (_options.Command is { } command)
        {
            // The program gets the basic system variables and what was added, not the application's secrets.
            var environment = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
            foreach (var (name, value) in _options.Environment)
                environment[name] = value;

            return new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = _options.Name,
                Command = command,
                Arguments = _options.Arguments,
                WorkingDirectory = _options.WorkingDirectoryPath,
                InheritEnvironmentVariables = false,
                EnvironmentVariables = environment
            });
        }

        return new HttpClientTransport(new HttpClientTransportOptions
        {
            Name = _options.Name,
            Endpoint = _options.Endpoint!,
            AdditionalHeaders = _options.Headers.ToDictionary(pair => pair.Key, pair => pair.Value)
        });
    }
}
