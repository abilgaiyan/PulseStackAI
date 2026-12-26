using FluentAssertions;
using Microsoft.Extensions.AI;
using PulseStack.Core.Chat;
using Xunit;

namespace PulseStack.Tests.Chat;

public sealed class CumulativeStreamingUsageChatClientTests
{
    private static UsageContent Usage(long input, long output) =>
        new(new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output });

    private static ChatResponseUpdate Text(string text, params AIContent[] extra) =>
        new() { Role = ChatRole.Assistant, Contents = [new TextContent(text), .. extra] };

    private static async Task<List<ChatResponseUpdate>> StreamAsync(params ChatResponseUpdate[] updates)
    {
        using var client = new CumulativeStreamingUsageChatClient(new StubClient(updates));
        var result = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
            result.Add(update);
        return result;
    }

    [Fact]
    public async Task Running_totals_on_every_chunk_become_one_final_usage_with_the_last_value()
    {
        var updates = await StreamAsync(
            Text("a", Usage(10, 1)),
            Text("b", Usage(10, 4)),
            Text("c", Usage(10, 9)));

        var response = updates.ToChatResponse();

        response.Text.Should().Be("abc");
        response.Usage!.InputTokenCount.Should().Be(10);
        response.Usage.OutputTokenCount.Should().Be(9);
        response.Usage.TotalTokenCount.Should().Be(19);
        updates.SelectMany(u => u.Contents).OfType<UsageContent>().Should().ContainSingle();
        updates.Last().Contents.Should().ContainSingle().Which.Should().BeOfType<UsageContent>();
    }

    [Fact]
    public async Task Without_the_decorator_the_assembler_would_overcount_these_chunks()
    {
        // Documents why the decorator exists: ToChatResponse sums every UsageContent it sees.
        var raw = new[] { Text("a", Usage(10, 1)), Text("b", Usage(10, 4)), Text("c", Usage(10, 9)) };

        raw.ToChatResponse().Usage!.InputTokenCount.Should().Be(30);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_single_final_usage_is_unchanged()
    {
        var updates = await StreamAsync(
            Text("a"),
            Text("b"),
            new ChatResponseUpdate { Contents = [Usage(5, 2)] });

        var response = updates.ToChatResponse();

        response.Text.Should().Be("ab");
        response.Usage!.TotalTokenCount.Should().Be(7);
    }

    [Fact]
    public async Task A_stream_without_usage_yields_no_usage()
    {
        var updates = await StreamAsync(Text("a"), Text("b"));

        updates.ToChatResponse().Usage.Should().BeNull();
        updates.Should().HaveCount(2);
    }

    private sealed class StubClient(IReadOnlyList<ChatResponseUpdate> updates) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var update in updates)
            {
                yield return update;
                await Task.Yield();
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
