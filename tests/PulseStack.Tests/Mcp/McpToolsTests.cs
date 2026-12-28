using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using PulseStack.Mcp;
using Xunit;

namespace PulseStack.Tests.Mcp;

public sealed class McpToolsTests
{
    private sealed class FakeServer : IMcpServerClient
    {
        public List<(string Tool, Dictionary<string, object?> Arguments)> Calls { get; } = [];

        public int ListCalls { get; private set; }

        public Func<string, McpCallResult> Respond { get; set; } = _ => new McpCallResult(false, "ok");

        public Exception? Fail { get; set; }

        public IReadOnlyList<McpToolInfo> Tools { get; set; } =
        [
            new McpToolInfo(
                "read_file",
                "Reads a file.",
                JsonNode.Parse("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""") as JsonObject,
                ReadOnly: true),
            new McpToolInfo("delete_file", "Deletes a file.", null, ReadOnly: false, Destructive: true),
            new McpToolInfo("write_file", "Writes a file.", null),
            new McpToolInfo("secret_tool", "Not offered to agents.", null, ReadOnly: true)
        ];

        public Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(Tools);
        }

        public Task<McpCallResult> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> arguments, CancellationToken cancellationToken = default)
        {
            if (Fail is not null)
                throw Fail;

            Calls.Add((toolName, new Dictionary<string, object?>(arguments)));
            return Task.FromResult(Respond(toolName));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static ServiceProvider Build(FakeServer server, Action<PulseStackAgentBuilder> agentTools, string[]? replies = null, int maxResult = 32_768)
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(replies ?? ["done"]));
        services.AddPulseStackApp("Mcp App", app => app
            .McpServer("files", s => s.Client(_ => server).MaxResultCharacters(maxResult))
            .Agent("Reader", agent =>
            {
                agent.Model("Scripted", "offline").Instructions("Use the tools.");
                agentTools(agent);
            })
            .Run("Reader"));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static ITool Tool(ServiceProvider provider, string name)
        => provider.GetServices<ITool>().Single(t => t.Name == name);

    [Fact]
    public void A_server_tool_becomes_a_tool_with_the_servers_description_and_schema()
    {
        using var provider = Build(new FakeServer(), a => a.McpTools("files", "read_file"));

        var tool = Tool(provider, "files_read_file");

        Assert.Equal("Reads a file.", tool.Description);
        Assert.Equal("MCP:files", tool.Category);
        Assert.Contains("mcp", tool.Tags);
        Assert.NotNull(tool.InputSchema);
        Assert.Equal("object", tool.InputSchema!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Only_the_listed_tools_are_offered()
    {
        using var provider = Build(new FakeServer(), a => a.McpTools("files", "read_file"));

        var names = provider.GetServices<ITool>().Select(t => t.Name).ToArray();

        Assert.Contains("files_read_file", names);
        Assert.DoesNotContain(names, n => n.Contains("secret", StringComparison.Ordinal));
        Assert.DoesNotContain(names, n => n.Contains("delete", StringComparison.Ordinal));
    }

    [Fact]
    public void The_server_is_asked_for_its_tools_once_however_many_are_used()
    {
        var server = new FakeServer();
        using var provider = Build(server, a => a.McpTools("files", "read_file", "write_file"));

        _ = provider.GetServices<ITool>().ToArray();

        Assert.Equal(1, server.ListCalls);
    }

    [Fact]
    public void Tools_not_marked_read_only_are_described_as_needing_confirmation()
    {
        using var provider = Build(new FakeServer(), a => a.McpTools("files", "read_file", "write_file", "delete_file"));

        var read = Tool(provider, "files_read_file").Descriptor;
        var write = Tool(provider, "files_write_file").Descriptor;
        var delete = Tool(provider, "files_delete_file").Descriptor;

        Assert.Equal(ToolActionType.Read, read.ActionType);
        Assert.False(read.RequiresConfirmation);
        Assert.False(read.IsDestructive);

        // No hints at all: nothing is assumed safe.
        Assert.True(write.RequiresConfirmation);
        Assert.True(write.IsDestructive);

        Assert.True(delete.RequiresConfirmation);
        Assert.True(delete.IsDestructive);
    }

    [Fact]
    public async Task Calling_the_tool_sends_the_arguments_to_the_server_and_returns_its_text()
    {
        var server = new FakeServer { Respond = _ => new McpCallResult(false, "file contents") };
        using var provider = Build(server, a => a.McpTools("files", "read_file"));

        using var input = JsonDocument.Parse("""{"path":"/data/a.txt","lines":3}""");
        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = input.RootElement.Clone() });

        Assert.True(result.IsSuccess);
        Assert.Equal("file contents", result.Value);
        var call = Assert.Single(server.Calls);
        Assert.Equal("read_file", call.Tool);
        Assert.Equal("/data/a.txt", ((JsonElement)call.Arguments["path"]!).GetString());
        Assert.Equal(3, ((JsonElement)call.Arguments["lines"]!).GetInt32());
    }

    [Fact]
    public async Task A_json_string_input_is_accepted()
    {
        var server = new FakeServer();
        using var provider = Build(server, a => a.McpTools("files", "read_file"));

        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = "{\"path\":\"x\"}" });

        Assert.True(result.IsSuccess);
        Assert.Equal("read_file", Assert.Single(server.Calls).Tool);
    }

    [Fact]
    public async Task An_input_that_is_not_an_object_is_a_failed_result()
    {
        var server = new FakeServer();
        using var provider = Build(server, a => a.McpTools("files", "read_file"));

        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = "[1,2]" });

        Assert.False(result.IsSuccess);
        Assert.Empty(server.Calls);
    }

    [Fact]
    public async Task An_error_reported_by_the_server_is_a_failed_result_with_its_text()
    {
        var server = new FakeServer { Respond = _ => new McpCallResult(true, "no such file") };
        using var provider = Build(server, a => a.McpTools("files", "read_file"));

        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = "{}" });

        Assert.False(result.IsSuccess);
        Assert.Equal("no such file", result.ErrorMessage);
    }

    [Fact]
    public async Task A_transport_failure_reports_the_exception_type_and_not_its_message()
    {
        var server = new FakeServer { Fail = new IOException("connection to /secret/path with token abc failed") };
        using var provider = Build(server, a => a.McpTools("files", "read_file"));

        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = "{}" });

        Assert.False(result.IsSuccess);
        Assert.Contains("IOException", result.ErrorMessage);
        Assert.DoesNotContain("secret", result.ErrorMessage);
        Assert.DoesNotContain("abc", result.ErrorMessage);
    }

    [Fact]
    public async Task A_long_result_is_cut_off_with_a_note()
    {
        var server = new FakeServer { Respond = _ => new McpCallResult(false, new string('x', 500)) };
        using var provider = Build(server, a => a.McpTools("files", "read_file"), maxResult: 100);

        var result = await Tool(provider, "files_read_file").ExecuteAsync(
            new ToolExecutionContext { ToolName = "files_read_file", Input = "{}" });

        var text = Assert.IsType<string>(result.Value);
        Assert.StartsWith(new string('x', 100), text);
        Assert.Contains("cut off after 100", text);
        Assert.True(text.Length < 200);
    }

    [Fact]
    public async Task An_agent_calls_an_mcp_tool_and_answers_from_its_result()
    {
        var server = new FakeServer { Respond = _ => new McpCallResult(false, "42 lines") };
        using var provider = Build(
            server,
            a => a.McpTools("files", "read_file"),
            ["{\"tool\":\"files_read_file\",\"input\":{\"path\":\"/data/a.txt\"}}", "The file has 42 lines."]);

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("How long is a.txt?");

        Assert.True(result.Success, result.Error);
        Assert.Equal("The file has 42 lines.", result.Output);
        var call = Assert.Single(server.Calls);
        Assert.Equal("read_file", call.Tool);
    }

    [Fact]
    public void A_tool_the_server_does_not_have_fails_and_names_the_ones_it_has()
    {
        using var provider = Build(new FakeServer(), a => a.McpTools("files", "missing_tool"));

        var exception = Assert.Throws<InvalidOperationException>(() => provider.GetServices<ITool>().ToArray());

        Assert.Contains("missing_tool", exception.Message);
        Assert.Contains("read_file", exception.Message);
    }

    [Fact]
    public void A_server_without_a_way_to_connect_is_rejected()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app.McpServer("files", _ => { })));

        Assert.Contains("Stdio", exception.Message);
    }

    [Fact]
    public void Stdio_settings_cannot_be_combined_with_http_settings()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app.McpServer("files", s => s.Http("https://example.com/mcp").Env("A", "b"))));
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app.McpServer("files", s => s.Stdio("npx").Bearer("t"))));
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app.McpServer("files", s => s.Stdio("npx").Http("https://example.com/mcp"))));
    }

    [Fact]
    public void An_address_that_is_not_http_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app.McpServer("files", s => s.Http("ftp://example.com"))));
    }

    [Fact]
    public void Server_and_tool_names_are_joined_into_a_name_models_accept()
    {
        Assert.Equal("my_server_get_weather_v2", McpNames.ToolName("my server", "get.weather v2"));
    }
}
