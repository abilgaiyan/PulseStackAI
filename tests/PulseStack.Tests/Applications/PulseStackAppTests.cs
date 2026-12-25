using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Applications;

public sealed class PulseStackAppTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pulsestack-app-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static ServiceProvider Build(
        Action<PulseStackAppBuilder> configure,
        params string[] responses)
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(responses));
        services.AddPulseStackApp("Test App", configure);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static void Scripted(PulseStackAgentBuilder agent)
        => agent.Model("Scripted", "offline").Instructions("Answer briefly.");

    [Fact]
    public async Task Runs_a_single_agent_application_offline()
    {
        await using var provider = Build(
            app => app.Agent("Analyst", Scripted).Run("Analyst"),
            "scripted reply");

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("hello");

        Assert.True(result.Success, result.Error);
        Assert.Equal("scripted reply", result.Output);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task Runs_steps_in_order_and_reports_each_step()
    {
        await using var provider = Build(
            app => app.Agent("First", Scripted).Agent("Second", Scripted).Run("First").Run("Second"),
            "done");

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("hello");

        Assert.True(result.Success, result.Error);
        var steps = ((ApplicationOperationResult.InvocationOutcome)result.Operation).Result.Steps;
        Assert.Contains(steps, s => s.StepName == "First");
        Assert.Contains(steps, s => s.StepName == "Second");
    }

    [Fact]
    public async Task Runs_parallel_agents_and_joins_their_output()
    {
        await using var provider = Build(
            app => app.Agent("A", Scripted).Agent("B", Scripted).Parallel("Checks", "A", "B"),
            "ok");

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("hello");

        Assert.True(result.Success, result.Error);
        Assert.Contains("ok", result.Output);
    }

    [Fact]
    public async Task Initialize_can_be_called_first_and_repeated()
    {
        await using var provider = Build(
            app => app.Agent("Analyst", Scripted).Run("Analyst"),
            "x", "y");
        var app = provider.GetRequiredService<IPulseStackApp>();

        await app.InitializeAsync();
        await app.InitializeAsync();

        Assert.True((await app.RunAsync("hello")).Success);
    }

    [Fact]
    public async Task Unregistered_provider_fails_initialization_with_an_exception()
    {
        var services = new ServiceCollection();
        services.AddPulseStackApp("Test App", app => app
            .Agent("Analyst", a => a.Model("Nobody", "none").Instructions("x"))
            .Run("Analyst"));
        await using var provider = services.BuildServiceProvider();

        await Assert.ThrowsAnyAsync<Exception>(
            () => provider.GetRequiredService<IPulseStackApp>().InitializeAsync());
    }

    [Fact]
    public async Task Persisted_application_restarts_and_rejects_changed_definitions()
    {
        void Declare(PulseStackAppBuilder app, string instructions) => app
            .Agent("Analyst", a => a.Model("Scripted", "offline").Instructions(instructions))
            .Run("Analyst")
            .PersistTo(_root);

        await using (var first = Build(app => Declare(app, "Answer briefly."), "one"))
        {
            Assert.True((await first.GetRequiredService<IPulseStackApp>().RunAsync("hi")).Success);
        }

        await using (var restarted = Build(app => Declare(app, "Answer briefly."), "two"))
        {
            var result = await restarted.GetRequiredService<IPulseStackApp>().RunAsync("hi");
            Assert.True(result.Success, result.Error);
            Assert.Equal("two", result.Output);
        }

        await using var changed = Build(app => Declare(app, "A different instruction."), "three");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => changed.GetRequiredService<IPulseStackApp>().InitializeAsync());
        Assert.Contains("differs", error.Message);
        Assert.Contains("PersistTo", error.Message);
    }

    [Fact]
    public void Only_one_application_per_service_collection()
    {
        var services = new ServiceCollection();
        services.AddPulseStackApp("One", app => app.Agent("A", Scripted).Run("A"));

        Assert.Throws<InvalidOperationException>(
            () => services.AddPulseStackApp("Two", app => app.Agent("A", Scripted).Run("A")));
    }

    [Theory]
    [InlineData("none", "declares no agents")]
    [InlineData("no-steps", "declares no steps")]
    [InlineData("unknown-agent", "no such agent is declared")]
    [InlineData("duplicate", "more than once")]
    [InlineData("no-model", "needs a model")]
    [InlineData("no-instructions", "needs instructions")]
    [InlineData("empty-parallel", "at least one agent")]
    public void Invalid_declarations_fail_when_registered(string scenario, string expected)
    {
        Action<PulseStackAppBuilder> configure = scenario switch
        {
            "none" => app => app.Run("A"),
            "no-steps" => app => app.Agent("A", Scripted),
            "unknown-agent" => app => app.Agent("A", Scripted).Run("B"),
            "duplicate" => app => app.Agent("A", Scripted).Agent("a", Scripted).Run("A"),
            "no-model" => app => app.Agent("A", a => a.Instructions("x")).Run("A"),
            "no-instructions" => app => app.Agent("A", a => a.Model("Scripted", "offline")).Run("A"),
            _ => app => app.Agent("A", Scripted).Parallel("P")
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddPulseStackApp("Test App", configure));
        Assert.Contains(expected, error.Message);
    }
}

public sealed class PulseStackIdsTests
{
    [Fact]
    public void Matches_the_published_RFC_4122_version_5_example()
    {
        var dns = new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8");

        Assert.Equal(
            new Guid("2ed6657d-e927-568b-95e1-2665a8aea6a2"),
            PulseStackIds.CreateVersion5(dns, "www.example.com"));
    }

    [Fact]
    public void Same_parts_give_the_same_id_and_different_parts_differ()
    {
        Assert.Equal(PulseStackIds.Create("app", "agent", "A"), PulseStackIds.Create("app", "agent", "A"));
        Assert.NotEqual(PulseStackIds.Create("app", "agent", "A"), PulseStackIds.Create("app", "agent", "B"));
        Assert.NotEqual(PulseStackIds.Create("ab", "c"), PulseStackIds.Create("a", "bc"));
        Assert.NotEqual(Guid.Empty, PulseStackIds.Create("app", "project"));
    }

    [Fact]
    public void Rejects_parts_containing_the_identity_separator()
    {
        Assert.Throws<ArgumentException>(() => PulseStackIds.Create("a\u001fb", "c"));
        Assert.Throws<ArgumentException>(() => PulseStackIds.Create("a", "b\u001fc"));
    }
}
