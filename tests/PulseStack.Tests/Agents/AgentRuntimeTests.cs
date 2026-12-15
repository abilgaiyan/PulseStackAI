using PulseStack.Agents.Runtime.Diagnostics;
using FluentAssertions;
using PulseStack.Agents.Runtime;
using PulseStack.Core.Security;
using PulseStack.Core.Tools;
using PulseStack.Tools.BuiltIn;
using PulseStack.Abstractions.Agents;
using PulseStack.Tests.Fakes;
using Xunit;

namespace PulseStack.Tests.Agents;

public class AgentRuntimeTests
{
    [Fact]
    public async Task Configured_settings_are_retained_across_tool_iterations()
    {
        var registry = new ToolRegistry();
        registry.Register(new CalculatorTool());
        using var client = new FakeChatClient([
            """{"tool":"calculator","input":"5 * 5"}""",
            "The result is 25."
        ]);
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()),
            null, 0.3f, registry, null, "test", null,
            new RuntimeEventDispatcher(), maxOutputTokens: 4096);
        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "Calculate 5 * 5",
            CurrentOutput = "Calculate 5 * 5"
        });
        Assert.Equal("The result is 25.", result.Text);
        Assert.Equal(2, client.Requests.Count);
        Assert.All(client.Requests, request =>
        {
            Assert.Equal(0.3f, request.Temperature);
            Assert.Equal(4096, request.MaxOutputTokens);
        });
    }

    [Fact]
    public async Task Streaming_settings_are_isolated_between_runtimes()
    {
        using var client = new FakeChatClient(["first"]);
        using var other = new FakeChatClient(["second"]);
        using var defaults = new FakeChatClient(["default"]);
        var executor = new ToolExecutor(new AllowAllToolAuthorizationService());
        var first = new AgentRuntime(client, executor, null, 0f, null, null, "test", null,
            new RuntimeEventDispatcher(), maxOutputTokens: 1024);
        var second = new AgentRuntime(other, executor, null, 0.3f, null, null, "test", null,
            new RuntimeEventDispatcher(), maxOutputTokens: 4096);
        var legacy = new AgentRuntime(defaults, executor, null, null, null);
        async Task<string> ReadAsync(AgentRuntime runtime)
        {
            var chunks = new List<string>();
            await foreach (var chunk in runtime.StreamAsync("test"))
                chunks.Add(chunk);
            return string.Concat(chunks);
        }
        Assert.Equal(new[] { "first", "second", "default" },
            await Task.WhenAll(ReadAsync(first), ReadAsync(second), ReadAsync(legacy)));
        Assert.Equal(((float?)0f, (int?)1024), Assert.Single(client.Requests));
        Assert.Equal(((float?)0.3f, (int?)4096), Assert.Single(other.Requests));
        Assert.Equal(((float?)null, (int?)null), Assert.Single(defaults.Requests));
    }

    [Fact]
    public async Task RunAsync_Should_Execute_Tool_And_Update_Context()
    {
        // Arrange
        var registry = new ToolRegistry();

        registry.Register(new CalculatorTool());

        var client = new FakeChatClient([
            """
            {
              "tool": "calculator",
              "input": "5 * 5"
            }
            """,
            "The result is 25."
        ]);

        var authorization = new AllowAllToolAuthorizationService();
        var executor = new ToolExecutor(authorization);

        var runtime = new AgentRuntime(
            client,
            executor,
            instructions: null,
            temperature: null,
            tools: registry);

        var context = new PipelineContext
        {
            Input = "What is 5 * 5?",
            CurrentOutput = "What is 5 * 5?"
        };

        // Act
        var result = await runtime.RunAsync(context);

        // Assert
        result.Text.Should().Be("The result is 25.");
        context.CurrentOutput.Should().Be("The result is 25.");
    }
}
