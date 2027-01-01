# Knowledge: searching your own documents

`PulseStack.Knowledge` turns documents into passages an agent can use. It implements `IKnowledgeSource`, the contract the agent runtime already understands: before an agent answers, the runtime asks every bound source for passages and adds them to the prompt as reference material.

> Status: in the repository, not yet part of the published package set. OpenAI, Azure OpenAI, Gemini, Ollama and the OpenAI-compatible providers supply embeddings (see "Choosing the embedding model"); other providers can register an `IEmbeddingGenerator<string, Embedding<float>>` themselves.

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

`FromFiles(directory, "*.md")` reads files when an agent first needs them, labelling passages with the file's path relative to the directory. `FromText(id, text)` adds a fixed document. `TopK`, `MinScore`, `MaxBytes` and `ChunkSize` tune the search. Without `Store(...)` the documents are embedded once per process and kept in memory.

## Saving the index

By default the chunks and embeddings live in memory, so every restart reads and embeds all documents again, which costs embedding calls. Add a store to keep them:

```csharp
.Knowledge("faq", k => k
    .FromFiles("docs/faq")
    .Embeddings("OpenAI", "text-embedding-3-small")
    .Store(new JsonFileKnowledgeStore("data/faq.knowledge.json")))
```

With a store, each start loads the saved chunks, embeds only new or changed documents (compared by a content hash that also covers the file name and chunk size), and removes documents whose files are gone. A restart with no changes makes no embedding calls for documents.

If the embedding model changes, the saved vectors no longer fit. The application then fails at setup with a message naming both models. Add `RebuildWhenModelChanges()` to clear the store and embed everything again. The model is the provider and model from `Embeddings(...)`; for a generator you registered yourself, it is taken from the generator's metadata when it reports one.

### Using your own database

A store is `IKnowledgeStore`, five small methods that only keep and return rows: `LoadAsync`, `SaveDocumentAsync`, `DeleteDocumentAsync`, `SaveEmbeddingModelAsync` and `ClearAsync`. Searching still runs in memory over what `LoadAsync` returns, so any database can implement it: SQL Server, PostgreSQL, Oracle, a cloud table or blob. Store the vector as a byte array (`float[]` as bytes) or base64 text. `JsonFileKnowledgeStore` is the reference. For a store built from injected services use `Store(provider => new MyStore(...))`.

### PostgreSQL

`PulseStack.Knowledge.Postgres` is the ready example (in the repository, not yet a published package):

```csharp
.Knowledge("faq", k => k
    .FromFiles("docs/faq")
    .Embeddings("OpenAI", "text-embedding-3-small")
    .Store(new PostgresKnowledgeStore(connectionString)))
```

It creates three plain tables (`pulsestack_knowledge_documents`, `_chunks`, `_meta`) the first time it is used and needs no extension. Pass `PostgresKnowledgeStoreOptions` to choose the schema and table prefix (give each knowledge its own prefix) or to turn off table creation when your migrations own the schema. Pass an existing `NpgsqlDataSource` instead of a connection string to share the application's pool. Vectors are `bytea`, so for SQL Server use `varbinary(max)` and for Oracle `BLOB` when you write your own.

This suits thousands of chunks. For larger collections a store with native vector search (pgvector, Qdrant) will implement `IKnowledgeIndex` itself in a later package.

## Choosing the embedding model

Name the provider and model on the knowledge itself:

```csharp
services.UseOpenAI(apiKey);

services.AddPulseStackApp("Support", app => app
    .Knowledge("faq", k => k.FromFiles("docs/faq").Embeddings("OpenAI", "text-embedding-3-small"))
    ...);
```

`UseOpenAI`, `UseAzureOpenAI`, `UseGemini`, `UseOllama` (for example `nomic-embed-text`) and `UseOpenAICompatible` register embedding support under their provider name; the match ignores case. There are two ways to reach a provider:

- **The provider's own package.** `Embeddings("Gemini", "gemini-embedding-001")` uses the Gemini API key you already gave `UseGemini`. `Embeddings("AzureOpenAI", "my-embedding-deployment")` names an embedding *deployment* in your Azure resource (the same meaning "model" has for Azure chat). `Embeddings("OpenAI", ...)` and `Embeddings("Ollama", ...)` work the same way.
- **An OpenAI-compatible endpoint.** Any service that offers the OpenAI `/embeddings` API can be registered with `UseOpenAICompatible("MyProvider", options => { options.Endpoint = ...; options.ApiKey = ...; })` and used as `Embeddings("MyProvider", "model-name")`. Use a name other than a built-in provider's name, and check that the service really offers embeddings: Groq and Anthropic do not, and Claude models are usually paired with a separate embedding provider.

The same provider can serve chat through one route and embeddings through the other. Without `Embeddings(...)`, an `IEmbeddingGenerator<string, Embedding<float>>` from the service collection is used. A provider with no embedding support fails at setup with the list of those that have it.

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
