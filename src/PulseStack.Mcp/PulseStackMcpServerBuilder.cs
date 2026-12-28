namespace PulseStack.Mcp;

/// <summary>Declares how to reach an MCP server: a program to start, or a URL.</summary>
public sealed class PulseStackMcpServerBuilder
{
    private readonly Dictionary<string, string> _environment = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);

    internal PulseStackMcpServerBuilder(string name) => Name = name;

    internal string Name { get; }

    internal string? Command { get; private set; }

    internal string[] Arguments { get; private set; } = [];

    internal string? WorkingDirectoryPath { get; private set; }

    internal Uri? Endpoint { get; private set; }

    internal IReadOnlyDictionary<string, string> Environment => _environment;

    internal IReadOnlyDictionary<string, string> Headers => _headers;

    internal Func<IServiceProvider, IMcpServerClient>? CustomClient { get; private set; }

    internal int MaxResultCharacters { get; private set; } = 32_768;

    /// <summary>
    /// Starts a program that speaks MCP over its standard input and output, for example
    /// <c>Stdio("npx", "-y", "@modelcontextprotocol/server-filesystem", "/data")</c>. The program starts the
    /// first time an agent needs one of its tools and receives only the variables you add with
    /// <see cref="Env"/> plus the basic system ones, not the application's own environment.
    /// </summary>
    public PulseStackMcpServerBuilder Stdio(string command, params string[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(arguments);

        EnsureUnset();
        Command = command;
        Arguments = arguments;
        return this;
    }

    /// <summary>Connects to an MCP server over HTTP (Streamable HTTP, falling back to SSE).</summary>
    public PulseStackMcpServerBuilder Http(string endpoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"'{endpoint}' is not an http or https address.", nameof(endpoint));

        EnsureUnset();
        Endpoint = uri;
        return this;
    }

    /// <summary>Uses your own client, for a transport the framework does not cover and for tests.</summary>
    public PulseStackMcpServerBuilder Client(Func<IServiceProvider, IMcpServerClient> create)
    {
        ArgumentNullException.ThrowIfNull(create);

        EnsureUnset();
        CustomClient = create;
        return this;
    }

    /// <summary>The directory a <see cref="Stdio"/> program starts in.</summary>
    public PulseStackMcpServerBuilder WorkingDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        WorkingDirectoryPath = directory;
        return this;
    }

    /// <summary>Adds an environment variable for a <see cref="Stdio"/> program, for example an API key it needs.</summary>
    public PulseStackMcpServerBuilder Env(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);

        _environment[name] = value;
        return this;
    }

    /// <summary>Adds a request header for an <see cref="Http"/> server.</summary>
    public PulseStackMcpServerBuilder Header(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);

        _headers[name] = value;
        return this;
    }

    /// <summary>Sends <c>Authorization: Bearer {token}</c> to an <see cref="Http"/> server.</summary>
    public PulseStackMcpServerBuilder Bearer(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        return Header("Authorization", "Bearer " + token);
    }

    /// <summary>
    /// The most characters of a tool's result given to the model; the rest is cut off with a note.
    /// Defaults to 32,768.
    /// </summary>
    public PulseStackMcpServerBuilder MaxResultCharacters(int characters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(characters, 1);

        MaxResultCharacters = characters;
        return this;
    }

    internal void Validate()
    {
        if (Command is null && Endpoint is null && CustomClient is null)
        {
            throw new InvalidOperationException(
                $"MCP server '{Name}' declares no way to connect. Call Stdio(...) or Http(...).");
        }

        if (Command is null && (_environment.Count > 0 || WorkingDirectoryPath is not null))
            throw new InvalidOperationException($"MCP server '{Name}': Env and WorkingDirectory apply only to Stdio.");

        if (Endpoint is null && _headers.Count > 0)
            throw new InvalidOperationException($"MCP server '{Name}': Header and Bearer apply only to Http.");
    }

    private void EnsureUnset()
    {
        if (Command is not null || Endpoint is not null || CustomClient is not null)
            throw new InvalidOperationException($"MCP server '{Name}' already declares how to connect.");
    }
}
