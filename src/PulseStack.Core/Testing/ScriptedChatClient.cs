using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;

namespace PulseStack.Core.Testing;

/// <summary>Offline chat client consuming one scripted text response per invocation.</summary>
public sealed class ScriptedChatClient : IChatClient
{
    private readonly object _gate = new();
    private readonly Queue<Func<ChatResponse>> _responses;
    private readonly List<ScriptedChatRequest> _requests = [];
    private bool _disposed;

    public ScriptedChatClient(IEnumerable<string> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);
        _responses = new Queue<Func<ChatResponse>>(responses.Select<string, Func<ChatResponse>>(text =>
            () => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))));
    }

    private ScriptedChatClient(IEnumerable<Func<ChatResponse>> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);
        _responses = new Queue<Func<ChatResponse>>(responses);
        if (_responses.Any(response => response is null))
            throw new ArgumentException("Script steps must not be null.", nameof(responses));
    }

    /// <summary>Creates a script of response factories, including factories that throw controlled failures.</summary>
    public static ScriptedChatClient FromResponses(IEnumerable<Func<ChatResponse>> responses) => new(responses);

    public IReadOnlyList<ScriptedChatRequest> Requests
    {
        get { lock (_gate) return _requests.ToArray(); }
    }

    public int RemainingResponses
    {
        get { lock (_gate) return _responses.Count; }
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = Consume(messages, options, false, cancellationToken);
        return Task.FromResult(response());
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = Consume(messages, options, true, cancellationToken);
        var result = response();
        foreach (var message in result.Messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate { Role = message.Role, Contents = message.Contents.ToList() };
        }
        if (result.Usage is { } usage)
            yield return new ChatResponseUpdate { Contents = [new UsageContent(usage)] };
        await Task.CompletedTask;
    }

    private Func<ChatResponse> Consume(IEnumerable<ChatMessage> messages, ChatOptions? options,
        bool streaming, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(messages);
        var snapshot = Array.AsReadOnly(messages.Select(message => message.Text).ToArray());
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (_responses.Count == 0)
                throw new InvalidOperationException("No scripted chat responses remain.");
            _requests.Add(new ScriptedChatRequest(snapshot, options?.Temperature,
                options?.MaxOutputTokens, streaming));
            return _responses.Dequeue();
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
        lock (_gate) _disposed = true;
    }
}

public sealed record ScriptedChatRequest(IReadOnlyList<string> Messages,
    float? Temperature, int? MaxOutputTokens, bool Streaming);
