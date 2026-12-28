using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using PulseStack.Abstractions.Security;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;

namespace PulseStack.AspNetCore;

/// <summary>A PulseStack tool presented to MCP clients. It runs through <see cref="IToolExecutor"/>, so authorization applies.</summary>
internal sealed class PulseStackMcpToolFunction : AIFunction
{
    private static readonly JsonElement EmptySchema = JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

    private readonly ITool _tool;
    private readonly JsonElement _schema;

    public PulseStackMcpToolFunction(ITool tool)
    {
        _tool = tool;
        _schema = tool.InputSchema is { } schema ? JsonDocument.Parse(schema.ToJsonString()).RootElement.Clone() : EmptySchema;
    }

    public override string Name => _tool.Name;

    public override string Description => _tool.Description;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var services = arguments.Services
            ?? throw new InvalidOperationException("The MCP request has no service provider, so the tool cannot be authorized.");

        var executor = services.GetRequiredService<IToolExecutor>();
        var input = JsonSerializer.SerializeToElement(arguments.ToDictionary(p => p.Key, p => p.Value));

        var result = await executor.ExecuteAsync(
            _tool,
            new ToolExecutionContext
            {
                ToolName = _tool.Name,
                Input = input,
                Services = services,
                SecurityContext = PulseStackMcpSecurity.From(services.GetService<IHttpContextAccessor>()?.HttpContext?.User)
            },
            cancellationToken).ConfigureAwait(false);

        // A tool's own failure text is written for the model, so it is passed on. Anything unexpected
        // is not an McpException, and the SDK reports it without its message.
        if (!result.IsSuccess)
            throw new McpException(result.ErrorMessage ?? $"The tool '{_tool.Name}' failed.");

        return result.Value is string text ? text : JsonSerializer.Serialize(result.Value);
    }
}

/// <summary>An application presented to MCP clients as one tool.</summary>
internal sealed class PulseStackMcpAppFunction(string name, string description, int maxInputLength) : AIFunction
{
    private readonly JsonElement _schema = JsonDocument.Parse(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["input"] = new JsonObject { ["type"] = "string", ["description"] = "The request for the application.", ["maxLength"] = maxInputLength }
        },
        ["required"] = new JsonArray("input"),
        ["additionalProperties"] = false
    }.ToJsonString()).RootElement.Clone();

    public override string Name => name;

    public override string Description => description;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var services = arguments.Services
            ?? throw new InvalidOperationException("The MCP request has no service provider.");

        var input = arguments.TryGetValue("input", out var value)
            ? value is JsonElement { ValueKind: JsonValueKind.String } element ? element.GetString() : value as string
            : null;

        if (string.IsNullOrWhiteSpace(input))
            throw new McpException("The input is required.");

        if (input.Length > maxInputLength)
            throw new McpException($"The input is longer than the {maxInputLength} characters allowed.");

        var result = await services.GetRequiredService<IPulseStackApp>().RunAsync(input, cancellationToken).ConfigureAwait(false);

        // A failed step's error is already free of internal detail (see the step failure classifier).
        if (!result.Success)
            throw new McpException(result.Error ?? "The application did not complete.");

        return result.Output ?? string.Empty;
    }
}

internal static class PulseStackMcpSecurity
{
    /// <summary>Maps the caller's claims to the framework's security context, for tool authorization.</summary>
    internal static SecurityContext From(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
            return new SecurityContext { IsAuthenticated = false };

        var scopes = principal.FindAll("scope").Concat(principal.FindAll("scp"))
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new SecurityContext
        {
            IsAuthenticated = true,
            UserId = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub"),
            TenantId = principal.FindFirstValue("tenant_id") ?? principal.FindFirstValue("tid"),
            Roles = principal.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray(),
            Scopes = scopes
        };
    }
}
