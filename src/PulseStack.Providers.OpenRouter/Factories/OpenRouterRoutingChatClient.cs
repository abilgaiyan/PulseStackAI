using Microsoft.Extensions.AI;
using OpenAI.Chat;

namespace PulseStack.Providers.OpenRouter.Factories;

internal sealed class OpenRouterRoutingChatClient(IChatClient innerClient, bool allowFallbacks)
    : DelegatingChatClient(innerClient)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, Configure(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, Configure(options), cancellationToken);

    private ChatOptions Configure(ChatOptions? options)
    {
        var configured = options?.Clone() ?? new ChatOptions();
        var previous = configured.RawRepresentationFactory;
        configured.RawRepresentationFactory = client =>
        {
            var raw = previous?.Invoke(client);
            var native = raw switch
            {
                null => new ChatCompletionOptions(),
                ChatCompletionOptions existing => existing,
                _ => throw new NotSupportedException("OpenRouter routing requires OpenAI chat completion options.")
            };
#pragma warning disable SCME0001
            native.Patch.Set("$.provider.allow_fallbacks"u8, allowFallbacks);
#pragma warning restore SCME0001
            return native;
        };
        return configured;
    }
}
