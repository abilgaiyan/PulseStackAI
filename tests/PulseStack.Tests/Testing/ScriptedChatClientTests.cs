using Microsoft.Extensions.AI;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Testing;

public sealed class ScriptedChatClientTests
{
    private static ChatMessage[] Messages() => [new(ChatRole.User, "inspect")];

    [Fact]
    public async Task Ordinary_and_streaming_consume_one_response_each()
    {
        using var client = new ScriptedChatClient(["first", "second", "third"]);
        Assert.Equal("first", (await client.GetResponseAsync(Messages())).Text);
        var updates = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync(Messages()))
            updates.Add(update.Text);
        Assert.Equal("second", Assert.Single(updates));
        Assert.Equal(1, client.RemainingResponses);
        Assert.Equal("third", (await client.GetResponseAsync(Messages())).Text);
        Assert.Equal(0, client.RemainingResponses);
        Assert.Equal(new[] { false, true, false }, client.Requests.Select(r => r.Streaming));
    }

    [Fact]
    public async Task Exhaustion_is_explicit_and_does_not_record_successful_invocation()
    {
        using var client = new ScriptedChatClient(["only"]);
        await client.GetResponseAsync(Messages());
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await client.GetResponseAsync(Messages()));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(Messages()))
                _ = update;
        });
        Assert.Single(client.Requests);
        Assert.Equal(0, client.RemainingResponses);
    }

    [Fact]
    public async Task Cancellation_does_not_consume_responses()
    {
        using var client = new ScriptedChatClient(["available"]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await client.GetResponseAsync(Messages(), cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(Messages(),
                cancellationToken: cancellation.Token))
                _ = update;
        });
        Assert.Empty(client.Requests);
        Assert.Equal(1, client.RemainingResponses);
    }

    [Fact]
    public async Task Captures_independent_request_snapshots()
    {
        using var client = new ScriptedChatClient(["first", "second"]);
        var messages = Messages();
        var options = new ChatOptions { Temperature = 0.3f, MaxOutputTokens = 1024 };
        await client.GetResponseAsync(messages, options);
        var requests = client.Requests;
        messages[0] = new ChatMessage(ChatRole.User, "changed");
        options.Temperature = 0.8f;
        options.MaxOutputTokens = 2048;
        await client.GetResponseAsync(messages, options);
        var first = Assert.Single(requests);
        Assert.Equal("inspect", Assert.Single(first.Messages));
        Assert.Equal(0.3f, first.Temperature);
        Assert.Equal(1024, first.MaxOutputTokens);
        Assert.Equal("changed", Assert.Single(client.Requests[1].Messages));
        Assert.Equal(0.8f, client.Requests[1].Temperature);
        Assert.Equal(2048, client.Requests[1].MaxOutputTokens);
    }

    [Fact]
    public async Task Disposal_rejects_execution_without_consuming_responses()
    {
        using var client = new ScriptedChatClient(["available"]);
        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await client.GetResponseAsync(Messages()));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(Messages()))
                _ = update;
        });
        Assert.Equal(1, client.RemainingResponses);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Clients_have_independent_scripts()
    {
        string[] script = ["first", "second"];
        using var first = new ScriptedChatClient(script);
        using var second = new ScriptedChatClient(script);
        script[0] = "changed";
        Assert.Equal("first", (await first.GetResponseAsync(Messages())).Text);
        Assert.Equal(2, second.RemainingResponses);
        Assert.Empty(second.Requests);
        Assert.Equal("first", (await second.GetResponseAsync(Messages())).Text);
    }

    [Fact]
    public async Task Concurrent_calls_consume_each_response_once()
    {
        var script = Enumerable.Range(0, 20).Select(i => $"response-{i}").ToArray();
        using var client = new ScriptedChatClient(script);
        var responses = await Task.WhenAll(script.Select(_ =>
            Task.Run(() => client.GetResponseAsync(Messages()))));
        Assert.Equal(script.OrderBy(x => x, StringComparer.Ordinal),
            responses.Select(r => r.Text).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(20, client.Requests.Count);
        Assert.Equal(0, client.RemainingResponses);
    }
}
