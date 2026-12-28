namespace PulseStack.Knowledge;

/// <summary>One stored document: its chunks with embeddings, and a hash of what they were made from.</summary>
/// <param name="Id">The document id.</param>
/// <param name="ContentHash">Identifies the content, name and chunk size the chunks were made from. A document whose hash is unchanged is not embedded again.</param>
/// <param name="Chunks">The chunks with their embeddings.</param>
public sealed record StoredDocument(string Id, string ContentHash, IReadOnlyList<IndexedChunk> Chunks);

/// <summary>Everything a store holds.</summary>
/// <param name="EmbeddingModel">The embedding model the vectors came from, or null for a new store.</param>
/// <param name="Documents">The stored documents.</param>
public sealed record KnowledgeStoreContents(string? EmbeddingModel, IReadOnlyList<StoredDocument> Documents);

/// <summary>
/// Where chunks and embeddings are saved so they survive a restart. This is all a database has to do: keep
/// rows and give them back. The search itself runs in memory over what <see cref="LoadAsync"/> returns,
/// so SQL Server, PostgreSQL, Oracle, a cloud table or a file can each implement it in a few methods.
/// </summary>
/// <remarks>
/// <para>
/// Methods are called one at a time for one store. Saving a document replaces any earlier version with the
/// same id and should be atomic, so a crash never leaves a document half-written.
/// </para>
/// <para>
/// This suits thousands of chunks. A store with its own vector search can be used directly as an
/// <see cref="IKnowledgeIndex"/> for larger collections.
/// </para>
/// </remarks>
public interface IKnowledgeStore
{
    /// <summary>Reads everything that was saved. A store that was never written returns no model and no documents.</summary>
    Task<KnowledgeStoreContents> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves a document, replacing any earlier version with the same id.</summary>
    Task SaveDocumentAsync(StoredDocument document, CancellationToken cancellationToken = default);

    /// <summary>Removes a document. A document that is not stored is ignored.</summary>
    Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default);

    /// <summary>Records which embedding model the stored vectors belong to.</summary>
    Task SaveEmbeddingModelAsync(string embeddingModel, CancellationToken cancellationToken = default);

    /// <summary>Removes every document and the recorded embedding model.</summary>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
