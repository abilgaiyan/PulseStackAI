using PulseStack.Core.Tools;

namespace PulseStack.AspNetCore;

/// <summary>What an MCP endpoint exposes, and who may call it. See <c>AddPulseStackMcpServer</c>.</summary>
public sealed class PulseStackMcpServerOptions
{
    private readonly List<string> _toolNames = [];
    private readonly List<Type> _toolTypes = [];
    private readonly List<(string Name, string Description)> _apps = [];
    private readonly List<string> _origins = [];

    internal IReadOnlyList<string> ToolNames => _toolNames;

    internal IReadOnlyList<Type> ToolTypes => _toolTypes;

    internal IReadOnlyList<(string Name, string Description)> Apps => _apps;

    internal IReadOnlyList<string> Origins => _origins;

    internal bool AnonymousAllowed { get; private set; }

    internal bool DestructiveAllowed { get; private set; }

    /// <summary>The server's name, shown to clients. Defaults to <c>PulseStack</c>.</summary>
    public string ServerName { get; set; } = "PulseStack";

    /// <summary>The longest accepted <c>input</c> of an application tool, in characters. Defaults to 65536.</summary>
    public int MaxInputLength { get; set; } = 64 * 1024;

    /// <summary>
    /// Exposes the tools declared on <typeparamref name="T"/>: its public methods marked <c>[Tool]</c>. The
    /// class is registered for you unless it already is. Only tools you list are ever offered.
    /// </summary>
    public PulseStackMcpServerOptions Tools<T>() where T : class
    {
        if (!_toolTypes.Contains(typeof(T)))
        {
            // Fails now, not at the first request, when the class has no [Tool] methods.
            _ = ToolServiceCollectionExtensions.DescribeTools(typeof(T));
            _toolTypes.Add(typeof(T));
        }

        return this;
    }

    /// <summary>Exposes a tool that is registered with the framework, such as one from <c>AddTool</c>, by name.</summary>
    public PulseStackMcpServerOptions Tool(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!_toolNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            _toolNames.Add(name);

        return this;
    }

    /// <summary>
    /// Exposes the whole application declared with <c>AddPulseStackApp</c> as one tool named
    /// <paramref name="name"/> that takes <c>{ "input": "..." }</c> and returns the application's output.
    /// </summary>
    public PulseStackMcpServerOptions App(string name, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (_apps.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"The MCP server already exposes an application tool named '{name}'.");

        _apps.Add((name, description));
        return this;
    }

    /// <summary>
    /// Origins allowed to call the endpoint from a browser, for example <c>https://app.example.com</c>. A
    /// request that carries an <c>Origin</c> header not in this list is refused, which blocks web pages and
    /// DNS-rebinding attacks from reaching a server on a private network. Clients that are not browsers send
    /// no <c>Origin</c> header and are not affected. Defaults to none.
    /// </summary>
    public PulseStackMcpServerOptions AllowOrigins(params string[] origins)
    {
        ArgumentNullException.ThrowIfNull(origins);

        _origins.AddRange(origins.Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.TrimEnd('/')));
        return this;
    }

    /// <summary>
    /// Lets tools that change data or are marked as needing confirmation be exposed. By default exposing
    /// one is refused at startup, because the caller is a remote program, not a person who can confirm.
    /// </summary>
    public PulseStackMcpServerOptions AllowDestructiveTools()
    {
        DestructiveAllowed = true;
        return this;
    }

    /// <summary>
    /// Allows callers without credentials. The endpoint is otherwise refused unless the mapped group has
    /// <c>RequireAuthorization(...)</c>, so that a server is never exposed unprotected by accident.
    /// </summary>
    public PulseStackMcpServerOptions AllowAnonymous()
    {
        AnonymousAllowed = true;
        return this;
    }
}
