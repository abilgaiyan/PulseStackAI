using Microsoft.Extensions.AI;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Testing;

public sealed class ScriptedResponseTests
{
    private static ChatMessage[] Messages() => [new(ChatRole.User, "inspect")];

    private static ChatResponse Response() => new(new ChatMessage(ChatRole.Assistant, "answer"))
    {
        Usage = new UsageDetails { InputTokenCount = 5, OutputTokenCount = 2, TotalTokenCount = 7 }
    };

    [Fact]
    public async Task Ordinary_response_preserves_usage()
    {
        using var client = ScriptedChatClient.FromResponses([Response]);
        var response = await client.GetResponseAsync(Messages());
        Assert.Equal("answer", response.Text);
        Assert.Equal(5L, response.Usage!.InputTokenCount);
        Assert.Equal(2L, response.Usage.OutputTokenCount);
        Assert.Equal(7L, response.Usage.TotalTokenCount);
        Assert.Equal(0, client.RemainingResponses);
    }

    [Fact]
    public async Task Streaming_preserves_message_and_usage()
    {
        using var client = ScriptedChatClient.FromResponses([Response, Response]);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(Messages()))
            updates.Add(update);
        Assert.Equal("answer", string.Concat(updates.Select(update => update.Text)));
        var usage = Assert.Single(updates.SelectMany(update => update.Contents).OfType<UsageContent>());
        Assert.Equal(7L, usage.Details.TotalTokenCount);
        Assert.Equal(1, client.RemainingResponses);
        Assert.True(Assert.Single(client.Requests).Streaming);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failure_consumes_one_step_and_allows_next_invocation(bool streaming)
    {
        using var client = ScriptedChatClient.FromResponses([
            () => throw new TimeoutException("scripted timeout"), Response]);
        var failure = await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            if (streaming)
            {
                await foreach (var update in client.GetStreamingResponseAsync(Messages()))
                    _ = update;
            }
            else
                await client.GetResponseAsync(Messages());
        });
        Assert.Equal("scripted timeout", failure.Message);
        Assert.Equal(1, client.RemainingResponses);
        Assert.Equal(streaming, Assert.Single(client.Requests).Streaming);
        Assert.Equal("answer", (await client.GetResponseAsync(Messages())).Text);
        Assert.Equal(0, client.RemainingResponses);
    }

    [Fact]
    public async Task Cancellation_does_not_invoke_response_factory()
    {
        var calls = 0;
        using var client = ScriptedChatClient.FromResponses([() => { calls++; return Response(); }]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await client.GetResponseAsync(Messages(), cancellationToken: cancellation.Token));
        Assert.Equal(0, calls);
        Assert.Equal(1, client.RemainingResponses);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Structured_tool_call_is_preserved()
    {
        using var client = ScriptedChatClient.FromResponses([
            () => new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-1", "calculator",
                    new Dictionary<string, object?> { ["expression"] = "5 * 5" })])),
            () => new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-2", "calculator")]))]);
        var response = await client.GetResponseAsync(Messages());
        var call = Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal("call-1", call.CallId);
        Assert.Equal("calculator", call.Name);
        Assert.Equal("5 * 5", call.Arguments!["expression"]);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(Messages()))
            updates.Add(update);
        Assert.Equal("call-2", Assert.Single(updates.SelectMany(update => update.Contents)
            .OfType<FunctionCallContent>()).CallId);
    }
}
