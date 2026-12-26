using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Applications;

public sealed class PulseStackAppStreamingTests
{
    private static ServiceProvider Build(Action<PulseStackAppBuilder> configure, params string[] responses)
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(responses));
        services.AddPulseStackApp("Stream App", configure);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static void Scripted(PulseStackAgentBuilder agent)
        => agent.Model("Scripted", "offline").Instructions("Answer briefly.");

    private static async Task<List<WorkflowProgressEvent>> CollectAsync(IPulseStackApp app, string input)
    {
        var events = new List<WorkflowProgressEvent>();
        await foreach (var progress in app.StreamAsync(input))
            events.Add(progress);
        return events;
    }

    [Fact]
    public async Task Streams_workflow_and_step_events_ending_with_the_result()
    {
        await using var provider = Build(
            app => app.Agent("First", Scripted).Agent("Second", Scripted).Run("First").Run("Second"),
            "done");

        var events = await CollectAsync(provider.GetRequiredService<IPulseStackApp>(), "hello");

        Assert.IsType<WorkflowStartedProgress>(events.First());
        Assert.Equal(new[] { "First", "Second" }, events.OfType<StepStartedProgress>().Select(e => e.StepName));
        Assert.Equal(2, events.OfType<StepCompletedProgress>().Count());
        var completed = Assert.IsType<WorkflowCompletedProgress>(events.Last());
        Assert.True(completed.Result.Success);
        Assert.Equal("done", completed.Result.FinalOutput);
    }

    [Fact]
    public async Task Stream_result_matches_RunAsync()
    {
        await using var provider = Build(
            app => app.Agent("Analyst", Scripted).Run("Analyst"),
            "same answer", "same answer");
        var app = provider.GetRequiredService<IPulseStackApp>();

        var run = await app.RunAsync("hello");
        var streamed = Assert.IsType<WorkflowCompletedProgress>((await CollectAsync(app, "hello")).Last());

        Assert.Equal(run.Success, streamed.Result.Success);
        Assert.Equal(run.Output, streamed.Result.FinalOutput);
    }

    [Fact]
    public async Task Stopping_early_releases_the_application_for_the_next_run()
    {
        await using var provider = Build(
            app => app.Agent("Analyst", Scripted).Run("Analyst"),
            "first", "second");
        var app = provider.GetRequiredService<IPulseStackApp>();

        await foreach (var progress in app.StreamAsync("hello"))
        {
            if (progress is StepStartedProgress) break;
        }

        var result = await app.RunAsync("again");
        Assert.True(result.Success, result.Error);
    }

    [Fact]
    public async Task A_cancelled_token_throws_OperationCanceledException()
    {
        await using var provider = Build(
            app => app.Agent("Analyst", Scripted).Run("Analyst"),
            "x");
        var app = provider.GetRequiredService<IPulseStackApp>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in app.StreamAsync("hello", cts.Token)) { }
        });
    }
}
