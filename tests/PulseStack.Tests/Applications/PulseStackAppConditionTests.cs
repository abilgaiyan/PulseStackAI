using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Applications;

public sealed class PulseStackAppConditionTests
{
    private static void Scripted(PulseStackAgentBuilder agent, string instructions)
        => agent.Model("Scripted", "offline").Instructions(instructions);

    /// <summary>Runs the app; every agent's model answers <paramref name="answer"/> and records its prompts.</summary>
    private static async Task<(PulseStackAppResult Result, string[] Prompts)> RunAsync(
        string answer, Action<PulseStackAppBuilder> configure)
    {
        var clients = new List<ScriptedChatClient>();
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () =>
        {
            var client = new ScriptedChatClient([answer]);
            clients.Add(client);
            return client;
        });
        services.AddPulseStackApp("Branching", configure);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("ticket text");

        var prompts = clients.SelectMany(c => c.Requests).Select(r => string.Join("\n", r.Messages)).ToArray();
        return (result, prompts);
    }

    private static void Configure(PulseStackAppBuilder app, PulseStackCondition condition, bool withElse)
    {
        app.Agent("Triage", a => Scripted(a, "TRIAGE-INSTRUCTIONS"))
            .Agent("Escalate", a => Scripted(a, "ESCALATE-INSTRUCTIONS"))
            .Agent("Archive", a => Scripted(a, "ARCHIVE-INSTRUCTIONS"))
            .Run("Triage")
            .If(condition, "Escalate", withElse ? "Archive" : null);
    }

    [Fact]
    public async Task True_condition_runs_the_then_agent_only()
    {
        var (result, prompts) = await RunAsync("URGENT: server down", app =>
            Configure(app, PulseStackCondition.OutputContains("urgent").IgnoreCase(), withElse: true));

        Assert.True(result.Success, result.Error);
        Assert.Contains(prompts, p => p.Contains("ESCALATE-INSTRUCTIONS"));
        Assert.DoesNotContain(prompts, p => p.Contains("ARCHIVE-INSTRUCTIONS"));
    }

    [Fact]
    public async Task False_condition_runs_the_else_agent_only()
    {
        var (result, prompts) = await RunAsync("routine question", app =>
            Configure(app, PulseStackCondition.OutputContains("urgent").IgnoreCase(), withElse: true));

        Assert.True(result.Success, result.Error);
        Assert.Contains(prompts, p => p.Contains("ARCHIVE-INSTRUCTIONS"));
        Assert.DoesNotContain(prompts, p => p.Contains("ESCALATE-INSTRUCTIONS"));
    }

    [Fact]
    public async Task False_condition_without_else_passes_the_previous_output_through()
    {
        var (result, prompts) = await RunAsync("routine question", app =>
            Configure(app, PulseStackCondition.OutputContains("urgent"), withElse: false));

        Assert.True(result.Success, result.Error);
        Assert.Equal("routine question", result.Output);
        Assert.DoesNotContain(prompts, p => p.Contains("ESCALATE-INSTRUCTIONS"));
    }

    [Fact]
    public async Task Not_inverts_the_condition()
    {
        var (result, prompts) = await RunAsync("routine question", app =>
            Configure(app, PulseStackCondition.OutputContains("urgent").Not(), withElse: true));

        Assert.True(result.Success, result.Error);
        Assert.Contains(prompts, p => p.Contains("ESCALATE-INSTRUCTIONS"));
    }

    [Fact]
    public void Condition_on_an_unknown_step_name_is_rejected()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Bad", app =>
                Configure(app, PulseStackCondition.OutputContains("x").OnStep("Missing"), withElse: false)));

        Assert.Contains("Missing", exception.Message);
    }

    [Fact]
    public void Branch_agent_must_be_declared()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Bad", app => app
                .Agent("Triage", a => Scripted(a, "t"))
                .Run("Triage")
                .If(PulseStackCondition.OutputIsEmpty(), "Ghost")));

        Assert.Contains("Ghost", exception.Message);
    }
}

public sealed class PulseStackAppRetryTests
{
    [Fact]
    public async Task Retry_runs_the_agent_again_after_a_failure()
    {
        var calls = 0;
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => ScriptedChatClient.FromResponses(
        [
            () =>
            {
                calls++;
                throw new InvalidOperationException("transient");
            },
            () =>
            {
                calls++;
                return new Microsoft.Extensions.AI.ChatResponse(
                    new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.Assistant, "recovered"));
            }
        ]));
        services.AddPulseStackApp("Retrying", app => app
            .Agent("Writer", a => a.Model("Scripted", "offline").Instructions("Write."))
            .Retry("Writer", 3));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("go");

        Assert.True(result.Success, result.Error);
        Assert.Equal("recovered", result.Output);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Retry_needs_at_least_one_attempt()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ServiceCollection().AddPulseStackApp("X", app => app.Retry("A", 0)));
    }
}

public sealed class PulseStackAppForEachTests
{
    [Fact]
    public async Task ForEach_runs_the_agent_once_per_line_and_joins_the_outputs()
    {
        var clients = new List<ScriptedChatClient>();
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () =>
        {
            var client = new ScriptedChatClient(["alpha", "beta", "gamma"]);
            clients.Add(client);
            return client;
        });
        services.AddPulseStackApp("Fan Out", app => app
            .Agent("Summarizer", a => a.Model("Scripted", "offline").Instructions("Summarize."))
            .ForEach("Summarizer"));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("first doc\n\nsecond doc\r\nthird doc");

        Assert.True(result.Success, result.Error);
        Assert.Equal(string.Join(Environment.NewLine, "alpha", "beta", "gamma"), result.Output);
        var prompts = clients.SelectMany(c => c.Requests).Select(r => string.Join("\n", r.Messages)).ToArray();
        Assert.Equal(3, prompts.Length);
        Assert.Contains("first doc", prompts[0]);
        Assert.Contains("second doc", prompts[1]);
        Assert.Contains("third doc", prompts[2]);
    }

    [Fact]
    public async Task ForEach_after_a_step_splits_that_steps_output()
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["one\ntwo", "ONE", "TWO"]));
        services.AddPulseStackApp("Planned", app => app
            .Agent("Planner", a => a.Model("Scripted", "offline").Instructions("Plan."))
            .Agent("Worker", a => a.Model("Scripted", "offline").Instructions("Work."))
            .Run("Planner")
            .ForEach("Worker"));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("go");

        Assert.True(result.Success, result.Error);
        // The Worker's own scripted client replays from its first reply, so the two runs return
        // "one\ntwo" and then "ONE"; getting two outputs proves the Worker ran once per planned line.
        Assert.Equal("one\ntwo" + Environment.NewLine + "ONE", result.Output);
    }
}

public sealed class PulseStackAppNamedModelTests
{
    [Fact]
    public async Task Agents_can_use_a_model_declared_once_on_the_application()
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["hello"]));
        services.AddPulseStackApp("Named", app => app
            .Model("default", "Scripted", "offline")
            .Agent("A", a => a.Model("default").Instructions("Say hello."))
            .Agent("B", a => a.Model("default").Instructions("Say hello."))
            .Run("A")
            .Run("B"));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("go");

        Assert.True(result.Success, result.Error);
        Assert.Equal("hello", result.Output);
    }

    [Fact]
    public void Unknown_model_name_is_rejected_with_the_declared_names()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Bad", app => app
                .Model("fast", "Scripted", "offline")
                .Agent("A", a => a.Model("slow").Instructions("x"))
                .Run("A")));

        Assert.Contains("slow", exception.Message);
        Assert.Contains("fast", exception.Message);
    }

    [Fact]
    public void Declaring_the_same_model_name_twice_is_rejected()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Bad", app => app
                .Model("fast", "Scripted", "offline")
                .Model("FAST", "Scripted", "other")));

        Assert.Contains("fast", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
