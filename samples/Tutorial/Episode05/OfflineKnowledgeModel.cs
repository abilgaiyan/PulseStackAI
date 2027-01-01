using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;

/// <summary>
/// An offline stand-in for a chat model. It does not understand anything: it finds the reference material the
/// knowledge source retrieved for the question and returns the start of it, so the sample shows retrieval
/// working without an API key. A real model would write an answer from that same material.
/// </summary>
internal sealed class OfflineKnowledgeModel : IChatClient
{
    public const string Provider = "OfflineKnowledge";
    public const string Model = "offline";
    private const string Marker = "Retrieved reference material";
    private const int MaxCharacters = 600;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Answer(messages))));

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new ChatResponseUpdate(ChatRole.Assistant, Answer(messages));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    internal static string Answer(IEnumerable<ChatMessage> messages)
    {
        foreach (var message in messages.Reverse())
        {
            var text = message.Text;
            var start = text.IndexOf(Marker, StringComparison.Ordinal);
            if (start < 0)
                continue;

            var lines = text[(start + Marker.Length)..]
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith("Source:", StringComparison.Ordinal))
                .ToArray();
            if (lines.Length == 0)
                break;

            var excerpt = string.Join(" ", lines);
            if (excerpt.Length > MaxCharacters)
                excerpt = excerpt[..MaxCharacters].TrimEnd() + "...";
            return "Offline mode (no model): the closest FAQ text I found is: " + excerpt +
                   " Set OPENAI_API_KEY for a written answer.";
        }

        return "Offline mode (no model): I found nothing in the FAQ about that. " +
               "Set OPENAI_API_KEY for real answers.";
    }

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<IModelCatalogSource>(new Catalog());
        services.AddSingleton(new ChatClientFactoryRegistration(Provider, new Factory()));
    }

    private sealed class Catalog : IModelCatalogSource
    {
        public IReadOnlyCollection<ProviderModelDescriptor> GetModels() => [new ProviderModelDescriptor(Provider, Model)];
    }

    private sealed class Factory : IChatClientFactory
    {
        public IChatClient Create(string model) =>
            model == Model ? new OfflineKnowledgeModel() : throw new ArgumentException("Unknown offline model.", nameof(model));
    }
}
