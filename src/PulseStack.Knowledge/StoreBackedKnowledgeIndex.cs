using System.Collections.Concurrent;

namespace PulseStack.Knowledge;

/// <summary>
/// An index that searches in memory and saves every change to an <see cref="IKnowledgeStore"/>. After a
/// restart <see cref="InitializeAsync"/> loads what was saved, so unchanged documents are not embedded again.
/// </summary>
public sealed class StoreBackedKnowledgeIndex : IHashTrackingKnowledgeIndex
{
    private readonly IKnowledgeStore _store;
    private readonly InMemoryKnowledgeIndex _memory = new();
    private readonly ConcurrentDictionary<string, string> _hashes = new(StringComparer.Ordinal);

    public StoreBackedKnowledgeIndex(IKnowledgeStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        _store = store;
    }

    public IReadOnlyCollection<string> DocumentIds => _hashes.Keys.ToArray();

    /// <summary>
    /// Loads the saved documents. When the store was made with another embedding model its vectors cannot
    /// be compared with new ones: this throws, or with <paramref name="rebuildWhenModelChanges"/> clears the
    /// store so every document is embedded again.
    /// </summary>
    /// <param name="embeddingModel">Identifies the model that will embed from now on.</param>
    public async Task InitializeAsync(
        string embeddingModel,
        bool rebuildWhenModelChanges,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);

        var contents = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);

        if (contents.EmbeddingModel is { } stored && !string.Equals(stored, embeddingModel, StringComparison.Ordinal))
        {
            if (!rebuildWhenModelChanges)
            {
                throw new InvalidOperationException(
                    $"The knowledge store was made with embedding model '{stored}' but the application now uses '{embeddingModel}'. " +
                    "Vectors from different models cannot be compared. Call RebuildWhenModelChanges() on the knowledge to embed " +
                    "everything again, or clear the store.");
            }

            await _store.ClearAsync(cancellationToken).ConfigureAwait(false);
            contents = new KnowledgeStoreContents(null, []);
        }

        foreach (var document in contents.Documents)
        {
            await _memory.UpsertAsync(document.Id, document.Chunks, cancellationToken).ConfigureAwait(false);
            _hashes[document.Id] = document.ContentHash;
        }

        if (contents.EmbeddingModel is null)
            await _store.SaveEmbeddingModelAsync(embeddingModel, cancellationToken).ConfigureAwait(false);
    }

    public string? GetContentHash(string documentId)
        => _hashes.TryGetValue(documentId, out var hash) ? hash : null;

    public Task UpsertAsync(string documentId, IReadOnlyList<IndexedChunk> chunks, CancellationToken cancellationToken = default)
        => UpsertAsync(documentId, string.Empty, chunks, cancellationToken);

    public async Task UpsertAsync(
        string documentId,
        string contentHash,
        IReadOnlyList<IndexedChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        ArgumentNullException.ThrowIfNull(contentHash);
        ArgumentNullException.ThrowIfNull(chunks);

        if (chunks.Count == 0)
        {
            await DeleteAsync(documentId, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Saved first: a failed save leaves the memory as it was, so memory never runs ahead of the store.
        await _store.SaveDocumentAsync(new StoredDocument(documentId, contentHash, chunks), cancellationToken).ConfigureAwait(false);
        await _memory.UpsertAsync(documentId, chunks, cancellationToken).ConfigureAwait(false);
        _hashes[documentId] = contentHash;
    }

    public async Task DeleteAsync(string documentId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);

        await _store.DeleteDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
        await _memory.DeleteAsync(documentId, cancellationToken).ConfigureAwait(false);
        _hashes.TryRemove(documentId, out _);
    }

    public Task<IReadOnlyList<IndexSearchHit>> SearchAsync(
        ReadOnlyMemory<float> query,
        int top,
        CancellationToken cancellationToken = default)
        => _memory.SearchAsync(query, top, cancellationToken);
}
