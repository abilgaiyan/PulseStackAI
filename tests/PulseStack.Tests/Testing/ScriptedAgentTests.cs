using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Runtime.Realization.Composition;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Security;
using PulseStack.Core.Testing;
using PulseStack.Core.Tools;
using Xunit;

namespace PulseStack.Tests.Testing;

public sealed class ScriptedAgentTests
{
    private static ChatResponse Response(string text) => new(new ChatMessage(ChatRole.Assistant, text))
    {
        Usage = new UsageDetails { InputTokenCount = 5, OutputTokenCount = 2, TotalTokenCount = 7 }
    };

    [Fact]
    public async Task Public_composition_executes_offline_and_reports_usage()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.UseScriptedModel("offline", () =>
            ScriptedChatClient.FromResponses([() => Response("machine healthy")]));
        using var authoring = services.BuildServiceProvider();
        var model = authoring.GetRequiredService<ModelAssetFactory>()
            .Create(new ModelAssetOptions("Scripted", "offline"));
        services.AddSingleton<IAsset>(model);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var definition = new AgentDefinitionFactory().Create(new AgentDefinitionOptions
        {
            Name = "MachineAgent",
            Goal = "Inspect machine status",
            Role = "Test worker",
            Model = new AssetReference(model.Type, model.Id, model.Urn, model.Version)
        });
        var agent = await scope.ServiceProvider.GetRequiredService<IAgentComposer>().ComposeAsync(definition);
        var result = await agent.RunAsync("inspect");
        Assert.Equal("machine healthy", result.Text);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal("Scripted", usage.Provider);
        Assert.Equal(7L, usage.TotalTokens);
    }

    [Fact]
    public async Task Tool_loop_aggregates_usage_and_returns_tool_result_to_model()
    {
        using var client = ScriptedChatClient.FromResponses([
            () => Response("""{"tool":"calculator","input":"5 * 5"}"""),
            () => Response("The result is 25.")]);
        var registry = new ToolRegistry();
        registry.Register(new PulseStack.Tools.BuiltIn.CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, 0.3f, registry,
            null, "offline", null, new RuntimeEventDispatcher(),
            provider: "Scripted", maxOutputTokens: 4096);
        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "Calculate 5 * 5", CurrentOutput = "Calculate 5 * 5"
        });
        Assert.Equal("The result is 25.", result.Text);
        Assert.Equal(14L, Assert.IsType<AIUsage>(result.Usage).TotalTokens);
        Assert.Equal(2, client.Requests.Count);
        Assert.Equal(0, client.RemainingResponses);
        Assert.Contains(client.Requests[1].Messages, message => message.Contains("25", StringComparison.Ordinal));
        Assert.All(client.Requests, request =>
        {
            Assert.Equal(0.3f, request.Temperature);
            Assert.Equal(4096, request.MaxOutputTokens);
        });
    }
    [Fact]
    public async Task Scripted_failure_preserves_exception_and_emits_failed_completion()
    {
        var failure = new TimeoutException("scripted provider timeout");
        using var client = ScriptedChatClient.FromResponses([
            () => throw failure, () => Response("recovered")]);
        var dispatcher = new RuntimeEventDispatcher();
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, null,
            null, "offline", null, dispatcher, provider: "Scripted");

        var observed = await Assert.ThrowsAsync<TimeoutException>(() => runtime.RunAsync(
            new PipelineContext { Input = "inspect", CurrentOutput = "inspect" }));
        Assert.Same(failure, observed);
        var started = Assert.Single(dispatcher.Events.OfType<PulseStack.Agents.Runtime.Diagnostics.Events.AgentStartedEvent>());
        var completed = Assert.Single(dispatcher.Events.OfType<PulseStack.Agents.Runtime.Diagnostics.Events.AgentCompletedEvent>());
        Assert.Equal(started.ExecutionId, completed.ExecutionId);
        Assert.False(completed.IsSuccess);
        Assert.Equal(failure.Message, completed.ErrorMessage);
        Assert.Equal(1, client.RemainingResponses);

        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "inspect again", CurrentOutput = "inspect again"
        });
        Assert.Equal("recovered", result.Text);
        Assert.Equal(7L, Assert.IsType<AIUsage>(result.Usage).TotalTokens);
        var completions = dispatcher.Events.OfType<PulseStack.Agents.Runtime.Diagnostics.Events.AgentCompletedEvent>().ToArray();
        Assert.Equal(2, completions.Length);
        Assert.True(completions[1].IsSuccess);
        Assert.Null(completions[1].ErrorMessage);
        Assert.Equal(0, client.RemainingResponses);
    }
}
