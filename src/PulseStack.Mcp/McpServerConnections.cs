using System.Collections.Concurrent;

namespace PulseStack.Mcp;

internal sealed record McpServerRegistration(string Name, PulseStackMcpServerBuilder Options);

/// <summary>One connection per declared server, shared by all of its tools.</summary>
internal sealed class McpServerConnections : IAsyncDisposable, IDisposable
{
    private readonly IReadOnlyDictionary<string, McpServerRegistration> _registrations;
    private readonly ConcurrentDictionary<string, Lazy<McpServerConnection>> _connections = new(StringComparer.OrdinalIgnoreCase);

    public McpServerConnections(IEnumerable<McpServerRegistration> registrations)
        => _registrations = registrations.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);

    public McpServerConnection Get(string server, IServiceProvider services)
    {
        if (!_registrations.TryGetValue(server, out var registration))
            throw new InvalidOperationException($"No MCP server named '{server}' is declared.");

        return _connections.GetOrAdd(server, _ => new Lazy<McpServerConnection>(() =>
        {
            var client = registration.Options.CustomClient?.Invoke(services) ?? new SdkMcpServerClient(registration.Options);
            return new McpServerConnection(server, client, registration.Options.ResultLimit);
        })).Value;
    }

    // A container disposed with Dispose() (not DisposeAsync()) needs this, or it throws.
    public void Dispose() => Task.Run(async () => await DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _connections.Values.Where(l => l.IsValueCreated))
            await connection.Value.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>A server's client plus its tool list, read once.</summary>
internal sealed class McpServerConnection(string name, IMcpServerClient client, int maxResultCharacters) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<McpToolInfo>? _tools;

    public string Name { get; } = name;

    public IMcpServerClient Client { get; } = client;

    public int MaxResultCharacters { get; } = maxResultCharacters;

    public async Task<IReadOnlyList<McpToolInfo>> GetToolsAsync(CancellationToken cancellationToken)
    {
        if (_tools is not null)
            return _tools;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _tools ??= await Client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public ValueTask DisposeAsync() => Client.DisposeAsync();
}
