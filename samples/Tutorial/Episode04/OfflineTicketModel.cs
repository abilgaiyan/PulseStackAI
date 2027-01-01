using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;

/// <summary>
/// A rule-based stand-in for a model so the episode runs with no key. It does not understand anything:
/// it looks at which agent is asking (from the system instructions) and answers from simple word checks.
/// Not part of the video; a real model replaces it when GROQ_API_KEY is set.
/// </summary>
internal sealed class OfflineTicketModel : IChatClient
{
    public const string Provider = "OfflineTickets";
    public const string Model = "offline";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Answer(messages.ToArray()))));

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new ChatResponseUpdate(ChatRole.Assistant, Answer(messages.ToArray()));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static string Answer(ChatMessage[] messages)
    {
        var instructions = string.Join(" ", messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
        var ticket = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;

        if (instructions.Contains("URGENT or ROUTINE", StringComparison.Ordinal))
        {
            var urgent = new[] { "down", "outage", "urgent", "cannot log in", "data loss" }
                .Any(word => ticket.Contains(word, StringComparison.OrdinalIgnoreCase));
            return $"{(urgent ? "URGENT" : "ROUTINE")}: {ticket}";
        }

        if (instructions.Contains("on-call", StringComparison.Ordinal))
            return $"Paged the on-call engineer. Customer told to expect a call within 15 minutes. Ticket: {ticket}";

        return $"Thanks for getting in touch. We will reply within one working day. Ticket: {ticket}";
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
            model == Model ? new OfflineTicketModel() : throw new ArgumentException("Unknown offline model.", nameof(model));
    }
}
