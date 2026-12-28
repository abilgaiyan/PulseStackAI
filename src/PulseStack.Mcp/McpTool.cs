using System.Text.Json;
using PulseStack.Abstractions.Tools;

namespace PulseStack.Mcp;

/// <summary>A tool that runs on an MCP server, presented to agents as an ordinary <see cref="ITool"/>.</summary>
internal sealed class McpTool : ITool
{
    private readonly McpServerConnection _connection;
    private readonly string _serverToolName;

    public McpTool(string name, string server, McpToolInfo info, McpServerConnection connection)
    {
        _connection = connection;
        _serverToolName = info.Name;

        Name = name;
        Description = string.IsNullOrWhiteSpace(info.Description) ? $"Tool '{info.Name}' from MCP server '{server}'." : info.Description;
        Category = McpNames.Category(server);
        Tags = ["mcp", server];
        InputSchema = info.InputSchema;

        // A server's hints decide the metadata, and nothing is assumed safe: a tool is read-only only when
        // the server says so, and counts as destructive unless the server says it is not.
        var readOnly = info.ReadOnly == true;
        var destructive = !readOnly && info.Destructive != false;
        Descriptor = new ToolDescriptor
        {
            Name = name,
            Description = Description,
            ActionType = readOnly ? ToolActionType.Read : destructive ? ToolActionType.Delete : ToolActionType.Execute,
            IsDestructive = destructive,
            RequiresConfirmation = !readOnly
        };
    }

    public string Name { get; }

    public string Description { get; }

    public string Category { get; }

    public IReadOnlyCollection<string> Tags { get; }

    public ToolDescriptor Descriptor { get; }

    public System.Text.Json.Nodes.JsonObject? InputSchema { get; }

    public async Task<IToolExecutionResult> ExecuteAsync(ToolExecutionContext context, CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, object?> arguments;
        try
        {
            arguments = ParseArguments(context.Input);
        }
        catch (JsonException exception)
        {
            return ToolExecutionResult.Failure($"Invalid JSON input for tool '{Name}': {exception.Message}");
        }

        McpCallResult result;
        try
        {
            result = await _connection.Client.CallToolAsync(_serverToolName, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // The exception text can hold command lines, paths or addresses, so only its type is reported.
            return ToolExecutionResult.Failure($"MCP server '{_connection.Name}' could not complete '{_serverToolName}' ({exception.GetType().Name}).");
        }

        var text = Truncate(result.Text, _connection.MaxResultCharacters);
        return result.IsError ? ToolExecutionResult.Failure(text) : ToolExecutionResult.Success(text);
    }

    private static string Truncate(string text, int limit)
        => text.Length <= limit ? text : text[..limit] + $"\n[result cut off after {limit} characters]";

    private static IReadOnlyDictionary<string, object?> ParseArguments(object? input)
    {
        JsonElement element;
        switch (input)
        {
            case null:
                return new Dictionary<string, object?>();
            case JsonElement json:
                element = json;
                break;
            case string text when string.IsNullOrWhiteSpace(text):
                return new Dictionary<string, object?>();
            case string text:
                element = JsonDocument.Parse(text).RootElement.Clone();
                break;
            default:
                element = JsonSerializer.SerializeToElement(input);
                break;
        }

        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return new Dictionary<string, object?>();

        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException("The input must be a JSON object.");

        return element.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone(), StringComparer.Ordinal);
    }
}

internal static class McpNames
{
    internal const string CategoryPrefix = "MCP:";

    internal static string Category(string server) => CategoryPrefix + server;

    /// <summary>The name the model sees: server and tool joined, restricted to what model APIs accept.</summary>
    internal static string ToolName(string server, string tool)
    {
        static string Clean(string value)
            => new(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());

        return $"{Clean(server)}_{Clean(tool)}";
    }
}
