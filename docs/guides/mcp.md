# MCP: using tools from MCP servers

`PulseStack.Mcp` lets an agent call tools that run on an [MCP](https://modelcontextprotocol.io) server, such as a file system, a database or a SaaS tool, without writing a wrapper for each one. Each tool appears to the agent as an ordinary PulseStack tool.

> Status: in the repository, not yet part of the published package set. It uses the MCP C# SDK 1.2, the newest version that fits the Microsoft.Extensions.AI version the framework is pinned to (10.4); newer SDK releases need a framework-wide package upgrade.

```csharp
services.AddPulseStackApp("Files", app => app
    .McpServer("files", s => s
        .Stdio("npx", "-y", "@modelcontextprotocol/server-filesystem", "/data"))
    .Agent("Reader", agent => agent
        .Model("OpenAI", "gpt-4o-mini")
        .Instructions("Answer questions about the files.")
        .McpTools("files", "read_file", "list_directory"))
    .Run("Reader"));
```

## Declaring a server

- `Stdio(command, args...)` starts a program that speaks MCP on its standard input and output. It gets the basic system environment plus what you add with `Env(name, value)`, not your application's own environment variables, so your API keys do not reach a third-party server by accident. `WorkingDirectory(dir)` sets where it starts.
- `Http(address)` connects to a remote server (Streamable HTTP, falling back to SSE). `Bearer(token)` or `Header(name, value)` add authentication.
- `MaxResultCharacters(n)` limits how much of a tool's result goes to the model (default 32,768); the rest is cut off with a note.

The server is contacted the first time an agent needs one of its tools, not when the application starts. If it cannot be started or has no such tool, that first run fails; a missing tool is reported with the names the server does offer.

## Choosing tools

`agent.McpTools("files", "read_file", ...)` lists exactly the tools the agent may use. A server's other tools are never shown to the model. The model sees each tool as `{server}_{tool}`, for example `files_read_file`, so tools from different servers cannot collide with each other or with your own `[Tool]` methods.

Descriptions and input schemas come from the server.

## Safety

- Only a tool the server marks read-only is treated as read-only. Any other tool is described as destructive and as requiring confirmation, because an MCP server is code you did not write. That is metadata for your `IToolAuthorizationService`; the default one does not prompt, so add one that does before giving an agent write tools.
- If a call fails in transit, the model is told only the exception type, since the message can hold paths, addresses or tokens.
- Treat tool results as untrusted text: a server can return anything, including instructions aimed at the model.

## Testing

`Client(provider => IMcpServerClient)` replaces the connection, so tests use a small fake instead of a real server. The same hook supports a transport the framework does not cover.
