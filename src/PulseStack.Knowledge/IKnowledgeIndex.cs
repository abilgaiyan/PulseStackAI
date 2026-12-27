namespace PulseStack.Knowledge;

/// <summary>A chunk ready to store, with its embedding.</summary>
/// <param name="Ordinal">Position of the chunk within its document.</param>
/// <param name="Label">Where the chunk came from, for example <c>refunds.md &gt; Late payments</c>.</param>
/// <param name="Text">The chunk text returned to the agent.</param>
/// <param name="Vector">The embedding of the chunk.</param>
public sealed record IndexedChunk(int Ordinal, string Label, string Text, ReadOnlyMemory<float> Vector);

/// <summary>One search result.</summary>
public sealed record IndexSearchHit(string DocumentId, string Label, string Text, double Score);

/// <summary>
/// Where chunks and their embeddings are stored. A vector database plugs in by implementing these three
/// methods; the in-memory implementation is for tests and small applications.
/// </summary>
public interface IKnowledgeIndex
{
    /// <summary>Replaces every chunk of <paramref name="documentId"/>. An empty list removes the document.</summary>
    Task UpsertAsync(string documentId, IReadOnlyList<IndexedChunk> chunks, CancellationToken cancellationToken = default);

    /// <summary>Removes every chunk of <paramref name="documentId"/>.</summary>
    Task DeleteAsync(string documentId, CancellationToken cancellationToken = default);

    /// <summary>Returns the best matches for the query embedding, highest score first. A higher score is closer.</summary>
    Task<IReadOnlyList<IndexSearchHit>> SearchAsync(
        ReadOnlyMemory<float> query,
        int top,
        CancellationToken cancellationToken = default);
}
