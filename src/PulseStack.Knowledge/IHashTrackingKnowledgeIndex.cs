namespace PulseStack.Knowledge;

/// <summary>
/// An index that remembers a content hash per document, so ingestion can skip documents that have not
/// changed and remove documents that are gone.
/// </summary>
public interface IHashTrackingKnowledgeIndex : IKnowledgeIndex
{
    /// <summary>The ids of every stored document.</summary>
    IReadOnlyCollection<string> DocumentIds { get; }

    /// <summary>The hash stored with a document, or null when it is not stored.</summary>
    string? GetContentHash(string documentId);

    /// <summary>Replaces every chunk of a document and records its hash.</summary>
    Task UpsertAsync(
        string documentId,
        string contentHash,
        IReadOnlyList<IndexedChunk> chunks,
        CancellationToken cancellationToken = default);
}
