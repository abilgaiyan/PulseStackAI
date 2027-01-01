// Episode 6: save the index, so a restart does not embed everything again.
// Offline: a word-matching stand-in, index saved to data/faq.knowledge.json.
// With OPENAI_API_KEY: real embeddings and answers.
// With PULSESTACK_POSTGRES (a connection string): the index is saved in PostgreSQL instead of a file.
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Knowledge;
using PulseStack.Knowledge.Postgres;
using PulseStack.Providers.OpenAI.DependencyInjection;

var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
var online = !string.IsNullOrWhiteSpace(apiKey);
var postgres = Environment.GetEnvironmentVariable("PULSESTACK_POSTGRES");

IKnowledgeStore store = string.IsNullOrWhiteSpace(postgres)
    ? new JsonFileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "data", "faq.knowledge.json"))
    : new PostgresKnowledgeStore(postgres);

var services = new ServiceCollection();

if (online)
    services.UseOpenAI(apiKey!);
else
{
    OfflineKnowledgeModel.Register(services);
    services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new OfflineEmbeddings());
}

services.AddPulseStackApp("faq-app", app => app
    .Model("assistant", online ? "OpenAI" : OfflineKnowledgeModel.Provider, online ? "gpt-4o-mini" : OfflineKnowledgeModel.Model)

    .Knowledge("faq", k =>
    {
        k.FromFiles(Path.Combine(AppContext.BaseDirectory, "faq"), "*.md")
         .TopK(3)
         .Store(store)                  // chunks and embeddings are saved; only changed files are embedded again
         .RebuildWhenModelChanges();    // a different embedding model rebuilds the index instead of failing

        if (online)
            k.Embeddings("OpenAI", "text-embedding-3-small");
    })

    .Agent("Support", a => a
        .Model("assistant")
        .Instructions("Answer only from the reference material. " +
                      "If it does not contain the answer, say you do not know and suggest contacting support.")
        .Knowledge("faq"))
    .Run("Support"));

await using var provider = services.BuildServiceProvider();
var support = provider.GetRequiredService<IPulseStackApp>();

foreach (var question in new[] { "How long do refunds take?", "When does my order ship?" })
{
    var result = await support.RunAsync(question);
    Console.WriteLine($"Q: {question}");
    Console.WriteLine($"A: {(result.Success ? result.Output : result.Error)}");
    Console.WriteLine();
}

if (!online)
    Console.WriteLine($"Texts embedded in this run: {OfflineEmbeddings.Embedded} (2 are the questions above; the rest are FAQ chunks).");
