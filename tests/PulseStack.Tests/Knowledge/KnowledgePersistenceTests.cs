using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using PulseStack.Knowledge;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class KnowledgePersistenceTests : IDisposable
{
    private const string Refunds = "# Refunds\nA refund is paid back to the original card within five business days.";
    private const string Shipping = "# Shipping\nOrders ship from the warehouse within two days.";

    private readonly string _directory = Directory.CreateTempSubdirectory("pulsestack-store-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string StorePath => Path.Combine(_directory, "knowledge.json");

    private static KnowledgeDocument Doc(string id, string text) => new(id, id, text);

    // A store that is not a file: proves any storage can plug in, and lets tests see what was written.
    private sealed class ListStore : IKnowledgeStore
    {
        public Dictionary<string, StoredDocument> Documents { get; } = [];

        public string? Model { get; set; }

        public int Saves { get; private set; }

        public Task<KnowledgeStoreContents> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new KnowledgeStoreContents(Model, Documents.Values.ToArray()));

        public Task SaveDocumentAsync(StoredDocument document, CancellationToken cancellationToken = default)
        {
            Saves++;
            Documents[document.Id] = document;
            return Task.CompletedTask;
        }

        public Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default)
        {
            Documents.Remove(documentId);
            return Task.CompletedTask;
        }

        public Task SaveEmbeddingModelAsync(string embeddingModel, CancellationToken cancellationToken = default)
        {
            Model = embeddingModel;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            Documents.Clear();
            Model = null;
            return Task.CompletedTask;
        }
    }

    private static async Task<(KnowledgeIngestor Ingestor, StoreBackedKnowledgeIndex Index, HashingEmbeddingGenerator Embedder)> OpenAsync(
        IKnowledgeStore store, string model = "test/model-a", bool rebuild = false)
    {
        var embedder = new HashingEmbeddingGenerator();
        var index = new StoreBackedKnowledgeIndex(store);
        await index.InitializeAsync(model, rebuild);
        return (new KnowledgeIngestor(embedder, index), index, embedder);
    }

    [Fact]
    public async Task A_second_start_embeds_nothing_when_no_document_changed()
    {
        var store = new JsonFileKnowledgeStore(StorePath);
        var first = await OpenAsync(store);
        var firstResult = await first.Ingestor.SyncAsync([Doc("refunds", Refunds), Doc("shipping", Shipping)]);

        var second = await OpenAsync(new JsonFileKnowledgeStore(StorePath));
        var secondResult = await second.Ingestor.SyncAsync([Doc("refunds", Refunds), Doc("shipping", Shipping)]);

        Assert.Equal(2, firstResult.Added);
        Assert.Equal(new KnowledgeSyncResult(0, 0, 2, 0), secondResult);
        Assert.Equal(0, second.Embedder.TextsEmbedded);
    }

    [Fact]
    public async Task Saved_chunks_are_searchable_after_a_restart_with_the_same_vectors()
    {
        var first = await OpenAsync(new JsonFileKnowledgeStore(StorePath));
        await first.Ingestor.SyncAsync([Doc("refunds", Refunds), Doc("shipping", Shipping)]);

        var second = await OpenAsync(new JsonFileKnowledgeStore(StorePath));
        var query = (await second.Embedder.GenerateAsync(["refund card business days"]))[0].Vector;
        var hits = await second.Index.SearchAsync(query, 1);

        var hit = Assert.Single(hits);
        Assert.Equal("refunds", hit.DocumentId);
        Assert.Contains("original card", hit.Text);
        Assert.Equal("refunds > Refunds", hit.Label);
    }

    [Fact]
    public async Task Only_a_changed_document_is_embedded_again_and_a_missing_one_is_removed()
    {
        var store = new ListStore();
        var first = await OpenAsync(store);
        await first.Ingestor.SyncAsync([Doc("refunds", Refunds), Doc("shipping", Shipping)]);

        var second = await OpenAsync(store);
        var result = await second.Ingestor.SyncAsync([Doc("refunds", Refunds + " Contact support.")]);

        Assert.Equal(new KnowledgeSyncResult(0, 1, 0, 1), result);
        Assert.Equal(["refunds"], store.Documents.Keys.ToArray());
        Assert.Equal(1, second.Embedder.Calls);
    }

    [Fact]
    public async Task A_new_document_is_added_to_a_store_that_already_has_others()
    {
        var store = new ListStore();
        await (await OpenAsync(store)).Ingestor.SyncAsync([Doc("refunds", Refunds)]);

        var second = await OpenAsync(store);
        var result = await second.Ingestor.SyncAsync([Doc("refunds", Refunds), Doc("shipping", Shipping)]);

        Assert.Equal(new KnowledgeSyncResult(1, 0, 1, 0), result);
    }

    [Fact]
    public async Task A_different_embedding_model_is_refused_with_a_clear_message()
    {
        var store = new ListStore();
        await (await OpenAsync(store, "test/model-a")).Ingestor.SyncAsync([Doc("refunds", Refunds)]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => OpenAsync(store, "test/model-b"));

        Assert.Contains("model-a", exception.Message);
        Assert.Contains("model-b", exception.Message);
        Assert.Contains("RebuildWhenModelChanges", exception.Message);
        Assert.Single(store.Documents);
    }

    [Fact]
    public async Task A_different_embedding_model_rebuilds_the_store_when_asked()
    {
        var store = new ListStore();
        await (await OpenAsync(store, "test/model-a")).Ingestor.SyncAsync([Doc("refunds", Refunds)]);

        var rebuilt = await OpenAsync(store, "test/model-b", rebuild: true);
        var result = await rebuilt.Ingestor.SyncAsync([Doc("refunds", Refunds)]);

        Assert.Equal(new KnowledgeSyncResult(1, 0, 0, 0), result);
        Assert.Equal("test/model-b", store.Model);
    }

    [Fact]
    public async Task Changing_the_chunk_size_embeds_documents_again()
    {
        var store = new ListStore();
        var index = new StoreBackedKnowledgeIndex(store);
        await index.InitializeAsync("test/model-a", false);
        var embedder = new HashingEmbeddingGenerator();
        await new KnowledgeIngestor(embedder, index, new ChunkingOptions { MaxChunkCharacters = 1000 }).SyncAsync([Doc("refunds", Refunds)]);

        var result = await new KnowledgeIngestor(embedder, index, new ChunkingOptions { MaxChunkCharacters = 200 }).SyncAsync([Doc("refunds", Refunds)]);

        Assert.Equal(1, result.Updated);
    }

    [Fact]
    public async Task A_failed_save_leaves_the_memory_unchanged()
    {
        var store = new FailingStore();
        var index = new StoreBackedKnowledgeIndex(store);
        await index.InitializeAsync("test/model-a", false);
        var ingestor = new KnowledgeIngestor(new HashingEmbeddingGenerator(), index);

        await Assert.ThrowsAsync<IOException>(() => ingestor.SyncAsync([Doc("refunds", Refunds)]));

        Assert.Empty(index.DocumentIds);
    }

    private sealed class FailingStore : IKnowledgeStore
    {
        public Task<KnowledgeStoreContents> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new KnowledgeStoreContents(null, []));

        public Task SaveDocumentAsync(StoredDocument document, CancellationToken cancellationToken = default)
            => Task.FromException(new IOException("disk full"));

        public Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SaveEmbeddingModelAsync(string embeddingModel, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ClearAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task A_corrupt_file_is_reported_with_its_path()
    {
        await File.WriteAllTextAsync(StorePath, "{ not json");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => new JsonFileKnowledgeStore(StorePath).LoadAsync());

        Assert.Contains(StorePath, exception.Message);
    }

    [Fact]
    public async Task The_json_file_keeps_no_temporary_file_behind()
    {
        var store = new JsonFileKnowledgeStore(Path.Combine(_directory, "nested", "knowledge.json"));
        await store.SaveEmbeddingModelAsync("test/model-a");

        Assert.Equal(["knowledge.json"], Directory.GetFiles(Path.Combine(_directory, "nested")).Select(Path.GetFileName).ToArray());
    }

    // End to end through the application facade.
    private IPulseStackApp BuildApp(HashingEmbeddingGenerator embedder, IKnowledgeStore store, bool rebuild = false, string model = "model-a")
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["answer"]));
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(embedder);
        services.AddPulseStackApp("Stored App", app => app
            .Knowledge("faq", k =>
            {
                k.FromText("refunds.md", Refunds).FromText("shipping.md", Shipping).Store(store);
                if (rebuild)
                    k.RebuildWhenModelChanges();
            })
            .Agent("Support", agent => agent.Model("Scripted", "offline").Instructions("Answer.").Knowledge("faq"))
            .Run("Support"));

        return services.BuildServiceProvider().GetRequiredService<IPulseStackApp>();
    }

    [Fact]
    public async Task An_application_with_a_store_embeds_once_across_restarts()
    {
        var firstEmbedder = new HashingEmbeddingGenerator();
        var first = await BuildApp(firstEmbedder, new JsonFileKnowledgeStore(StorePath)).RunAsync("refund card");

        var secondEmbedder = new HashingEmbeddingGenerator();
        var second = await BuildApp(secondEmbedder, new JsonFileKnowledgeStore(StorePath)).RunAsync("refund card");

        Assert.True(first.Success, first.Error);
        Assert.True(second.Success, second.Error);
        Assert.True(firstEmbedder.TextsEmbedded >= 2);
        // Only the question is embedded on the second start.
        Assert.Equal(1, secondEmbedder.TextsEmbedded);
    }

    [Fact]
    public async Task A_model_change_in_an_application_fails_at_setup_with_its_message()
    {
        var store = new ListStore { Model = "embeddings/other-model" };
        var app = BuildApp(new HashingEmbeddingGenerator(), store);

        var exception = await Record.ExceptionAsync(() => app.RunAsync("refund"));
        var result = exception is null ? await app.RunAsync("refund") : null;

        var message = exception?.ToString() ?? result?.Error ?? string.Empty;
        Assert.Contains("other-model", message);
    }
}
