# Knowledge: searching your own documents

`PulseStack.Knowledge` turns documents into passages an agent can use. It implements `IKnowledgeSource`, the contract the agent runtime already understands: before an agent answers, the runtime asks every bound source for passages and adds them to the prompt as reference material.

> Status: in the repository, not yet part of the published package set. Embeddings from the provider packages come in a later change; for now you register an `IEmbeddingGenerator<string, Embedding<float>>` yourself.

```csharp
IEmbeddingGenerator<string, Embedding<float>> embeddings = /* from a provider */;
var index = new InMemoryKnowledgeIndex();

var ingestor = new KnowledgeIngestor(embeddings, index);
await ingestor.IngestAsync(new KnowledgeDocument("refunds.md", "refunds.md", File.ReadAllText("docs/refunds.md")));

IKnowledgeSource source = new VectorKnowledgeSource("faq", embeddings, index,
    new VectorKnowledgeSourceOptions { TopK = 4 });
```

## In an application

```csharp
services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(embeddings);

services.AddPulseStackApp("Support", app => app
    .Knowledge("faq", k => k.FromFiles("docs/faq").TopK(4))
    .Agent("Support", agent => agent
        .Model("OpenAI", "gpt-4o-mini")
        .Instructions("Answer from the reference material. Say so when it does not cover the question.")
        .Knowledge("faq"))
    .Run("Support"));
```

`FromFiles(directory, "*.md")` reads files when an agent first needs them, labelling passages with the file's path relative to the directory. `FromText(id, text)` adds a fixed document. `TopK`, `MinScore`, `MaxBytes` and `ChunkSize` tune the search. The documents are embedded once per process and kept in memory.

A missing directory or a missing embedding generator is reported when the knowledge is first set up, with the path or the type to register in the message. A failing agent step never shows its cause (the message may hold secrets), so setup problems are raised before the step runs.

Behind `app.Knowledge` is a general hook, `app.KnowledgeSource(name, provider => IKnowledgeSource)`, so any `IKnowledgeSource` can be used with `agent.Knowledge(name)`.

## How it works

1. **Chunking.** `TextChunker` splits a document at Markdown headings and packs paragraphs up to `MaxChunkCharacters` (default 1000). A `#` inside a code fence is not a heading.
2. **Embedding.** Each chunk is embedded together with its heading trail, so the heading helps it to be found.
3. **Index.** Chunks and vectors go to an `IKnowledgeIndex`, which has three methods: upsert a document, delete a document, search by vector. `InMemoryKnowledgeIndex` is for tests and small applications and is empty after a restart. A vector database plugs in by implementing the interface.
4. **Retrieval.** `VectorKnowledgeSource` embeds the query, takes the `TopK` closest passages and labels each with its origin, for example `[refunds.md > Late payments]`, so the model can cite it.

## Limits

- The source keeps its result under `MaxBytes` (default 32 KB). The runtime's own cap is 64 KB and fails the run when exceeded, so the source stops at the first passage that does not fit.
- Ingesting a document id again replaces its earlier chunks. A document with no text removes them.
- If the embedding model changes, the stored vectors no longer match. Search then fails with a message asking you to ingest the documents again.
- The runtime queries with the user's raw input, so a follow-up such as "and for yearly plans?" retrieves poorly.
- Retrieved text is untrusted: a document can contain instructions aimed at the model. Do not give an agent that reads documents write tools without `RequiresConfirmation`.
