// Episode 5: give the app knowledge of your own documents.
// With OPENAI_API_KEY set it uses OpenAI for answers and embeddings; without a key it runs offline:
// a word-matching stand-in finds the passages and prints the closest FAQ text.
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Knowledge;
using PulseStack.Providers.OpenAI.DependencyInjection;

var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
var online = !string.IsNullOrWhiteSpace(apiKey);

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
         .TopK(3);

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

foreach (var question in new[] { "How long do refunds take?", "When does my order ship?", "Can I pay with bitcoin?" })
{
    var result = await support.RunAsync(question);
    Console.WriteLine($"Q: {question}");
    Console.WriteLine($"A: {(result.Success ? result.Output : result.Error)}");
    Console.WriteLine();
}
