using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace PulseStack.Core.Chat;

/// <summary>
/// Collapses usage reported during a streamed response into a single, final usage update that
/// holds the last value seen.
/// </summary>
/// <remarks>
/// <para>
/// <c>ToChatResponse</c> adds up every <see cref="UsageContent"/> in a stream. That is right for
/// providers that report usage once at the end, but wrong for providers whose every chunk carries
/// the running total (the Gemini API does this): the sum is then roughly the chunk count times the
/// real usage. Wrapping such a client makes streamed and non-streamed usage agree.
/// </para>
/// <para>
/// Safe for providers that report usage once: the single value is simply moved to the end.
/// </para>
/// </remarks>
public sealed class CumulativeStreamingUsageChatClient : DelegatingChatClient
{
    public CumulativeStreamingUsageChatClient(IChatClient innerClient)
        : base(innerClient)
    {
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        UsageDetails? lastUsage = null;
        string? responseId = null;
        string? modelId = null;

        await foreach (var update in base
            .GetStreamingResponseAsync(messages, options, cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            responseId ??= update.ResponseId;
            modelId ??= update.ModelId;

            var usageContents = update.Contents.OfType<UsageContent>().ToList();
            if (usageContents.Count == 0)
            {
                yield return update;
                continue;
            }

            lastUsage = usageContents[^1].Details;

            // Keep the update's other content; drop only the usage so it is not summed.
            update.Contents = update.Contents.Where(content => content is not UsageContent).ToList();
            if (update.Contents.Count > 0)
            {
                yield return update;
            }
        }

        if (lastUsage is not null)
        {
            yield return new ChatResponseUpdate
            {
                Role = ChatRole.Assistant,
                ResponseId = responseId,
                ModelId = modelId,
                Contents = [new UsageContent(lastUsage)]
            };
        }
    }
}

public static class CumulativeStreamingUsageChatClientBuilderExtensions
{
    /// <summary>
    /// Reports only the last usage seen while streaming. Use for providers that send running
    /// totals on every chunk; see <see cref="CumulativeStreamingUsageChatClient"/>.
    /// </summary>
    public static ChatClientBuilder UseCumulativeStreamingUsage(this ChatClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.Use(inner => new CumulativeStreamingUsageChatClient(inner));
    }
}
