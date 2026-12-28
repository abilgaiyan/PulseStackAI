using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using PulseStack.Knowledge;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class PulseStackAppKnowledgeTests
{
    private const string Refunds = "# Refunds\nA refund is paid back to the original card within five business days.";
    private const string Shipping = "# Shipping\nOrders ship from the warehouse within two days.";

    private sealed class Harness
    {
        public required IPulseStackApp App { get; init; }

        public required HashingEmbeddingGenerator Embedder { get; init; }

        public required List<ScriptedChatClient> Clients { get; init; }

        public string[] Prompts => Clients.SelectMany(c => c.Requests).Select(r => string.Join("\n", r.Messages)).ToArray();
    }

    private static Harness Create(Action<PulseStackAppBuilder> configure, bool registerEmbedder = true)
    {
        var embedder = new HashingEmbeddingGenerator();
        var clients = new List<ScriptedChatClient>();
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () =>
        {
            var client = new ScriptedChatClient(["answer"]);
            clients.Add(client);
            return client;
        });
        if (registerEmbedder)
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(embedder);
        services.AddPulseStackApp("Knowledge App", configure);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        return new Harness { App = provider.GetRequiredService<IPulseStackApp>(), Embedder = embedder, Clients = clients };
    }

    private static void SupportAgent(PulseStackAgentBuilder agent)
        => agent.Model("Scripted", "offline").Instructions("Answer from the reference material.").Knowledge("faq");

    [Fact]
    public async Task Agent_receives_the_matching_passage_in_its_prompt()
    {
        var harness = Create(app => app
            .Knowledge("faq", k => k.FromText("refunds.md", Refunds).FromText("shipping.md", Shipping))
            .Agent("Support", SupportAgent)
            .Run("Support"));

        var result = await harness.App.RunAsync("How are refunds paid back to my card?");

        Assert.True(result.Success, result.Error);
        var prompt = Assert.Single(harness.Prompts);
        Assert.Contains("Retrieved reference material", prompt);
        Assert.Contains("original card", prompt);
        Assert.Contains("[refunds.md > Refunds]", prompt);
    }

    [Fact]
    public async Task Files_in_a_directory_are_read_with_their_relative_path_as_the_label()
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-knowledge-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "policies"));
            await File.WriteAllTextAsync(Path.Combine(directory, "policies", "refunds.md"), Refunds);
            await File.WriteAllTextAsync(Path.Combine(directory, "ignored.txt"), "# Ignored\nNot a markdown file.");
            var harness = Create(app => app
                .Knowledge("faq", k => k.FromFiles(directory))
                .Agent("Support", SupportAgent)
                .Run("Support"));

            var result = await harness.App.RunAsync("refund card business days");

            Assert.True(result.Success, result.Error);
            var prompt = Assert.Single(harness.Prompts);
            Assert.Contains("[policies/refunds.md > Refunds]", prompt);
            Assert.DoesNotContain("Not a markdown file", prompt);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Documents_are_embedded_once_across_runs()
    {
        var harness = Create(app => app
            .Knowledge("faq", k => k.FromText("refunds.md", Refunds))
            .Agent("Support", SupportAgent)
            .Run("Support"));

        await harness.App.RunAsync("refund card");
        var afterFirst = harness.Embedder.TextsEmbedded;
        await harness.App.RunAsync("refund days");

        // One chunk plus one query on the first run; only the query on the second.
        Assert.Equal(2, afterFirst);
        Assert.Equal(afterFirst + 1, harness.Embedder.TextsEmbedded);
    }

    [Fact]
    public async Task A_missing_embedding_generator_fails_with_a_message_that_says_what_to_register()
    {
        var harness = Create(app => app
            .Knowledge("faq", k => k.FromText("refunds.md", Refunds))
            .Agent("Support", SupportAgent)
            .Run("Support"), registerEmbedder: false);

        var exception = await Record.ExceptionAsync(() => harness.App.RunAsync("refund"));
        var result = exception is null ? await harness.App.RunAsync("refund") : null;

        var message = exception?.ToString() ?? result?.Error ?? string.Empty;
        Assert.Contains("IEmbeddingGenerator", message);
    }

    [Fact]
    public async Task A_missing_directory_fails_with_its_path()
    {
        var missing = Path.Combine(Path.GetTempPath(), "pulsestack-missing-" + Guid.NewGuid().ToString("N"));
        var harness = Create(app => app
            .Knowledge("faq", k => k.FromFiles(missing))
            .Agent("Support", SupportAgent)
            .Run("Support"));

        var exception = await Record.ExceptionAsync(() => harness.App.RunAsync("refund"));
        var result = exception is null ? await harness.App.RunAsync("refund") : null;

        var message = exception?.ToString() ?? result?.Error ?? string.Empty;
        Assert.Contains(missing, message);
    }

    [Fact]
    public void An_agent_must_use_declared_knowledge()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app
                .Knowledge("manual", k => k.FromText("a", "text"))
                .Agent("Support", SupportAgent)
                .Run("Support")));

        Assert.Contains("faq", exception.Message);
        Assert.Contains("manual", exception.Message);
    }

    [Fact]
    public void Knowledge_declared_twice_is_rejected()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app
                .Knowledge("faq", k => k.FromText("a", "text"))
                .Knowledge("FAQ", k => k.FromText("b", "text"))));

        Assert.Contains("faq", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Knowledge_without_documents_is_rejected()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackApp("Bad", app => app
                .Knowledge("faq", k => k.TopK(2))));

        Assert.Contains("declares no documents", exception.Message);
    }
}
