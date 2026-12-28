using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace PulseStack.Knowledge;

/// <summary>Reads documents, splits them into chunks, embeds the chunks and stores them in an index.</summary>
public sealed class KnowledgeIngestor
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddings;
    private readonly IKnowledgeIndex _index;
    private readonly ChunkingOptions _chunking;

    public KnowledgeIngestor(
        IEmbeddingGenerator<string, Embedding<float>> embeddings,
        IKnowledgeIndex index,
        ChunkingOptions? chunking = null)
    {
        ArgumentNullException.ThrowIfNull(embeddings);
        ArgumentNullException.ThrowIfNull(index);

        _embeddings = embeddings;
        _index = index;
        _chunking = chunking ?? new ChunkingOptions();
    }

    /// <summary>
    /// Stores <paramref name="document"/>, replacing any earlier version with the same id. Each chunk is
    /// embedded together with its heading trail, so the heading helps the chunk to be found. A document
    /// with no text removes the earlier version.
    /// </summary>
    /// <returns>The number of chunks stored.</returns>
    public async Task<int> IngestAsync(KnowledgeDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(document.Id);
        ArgumentNullException.ThrowIfNull(document.Text);

        var chunks = TextChunker.Chunk(document.Text, _chunking);
        if (chunks.Count == 0)
        {
            await _index.DeleteAsync(document.Id, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        var inputs = chunks
            .Select(chunk => chunk.Heading.Length == 0 ? chunk.Text : $"{chunk.Heading}\n{chunk.Text}")
            .ToArray();

        var embeddings = await _embeddings.GenerateAsync(inputs, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (embeddings.Count != chunks.Count)
        {
            throw new InvalidOperationException(
                $"The embedding generator returned {embeddings.Count} embeddings for {chunks.Count} chunks of '{document.Name}'.");
        }

        var indexed = new IndexedChunk[chunks.Count];
        for (var i = 0; i < chunks.Count; i++)
        {
            var label = chunks[i].Heading.Length == 0 ? document.Name : $"{document.Name} > {chunks[i].Heading}";
            indexed[i] = new IndexedChunk(i, label, chunks[i].Text, embeddings[i].Vector);
        }

        if (_index is IHashTrackingKnowledgeIndex tracking)
            await tracking.UpsertAsync(document.Id, ContentHash(document), indexed, cancellationToken).ConfigureAwait(false);
        else
            await _index.UpsertAsync(document.Id, indexed, cancellationToken).ConfigureAwait(false);

        return indexed.Length;
    }

    /// <summary>
    /// Brings the index in line with <paramref name="documents"/>, which are the complete set. With an index
    /// that tracks hashes, documents whose content has not changed are skipped (no embedding calls), changed
    /// and new ones are embedded, and stored documents that are no longer listed are removed. With any other
    /// index every document is ingested and nothing is removed.
    /// </summary>
    public async Task<KnowledgeSyncResult> SyncAsync(
        IReadOnlyList<KnowledgeDocument> documents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var tracking = _index as IHashTrackingKnowledgeIndex;
        int added = 0, updated = 0, unchanged = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var document in documents)
        {
            seen.Add(document.Id);
            var stored = tracking?.GetContentHash(document.Id);

            if (stored is not null && string.Equals(stored, ContentHash(document), StringComparison.Ordinal))
            {
                unchanged++;
                continue;
            }

            await IngestAsync(document, cancellationToken).ConfigureAwait(false);
            if (stored is null)
                added++;
            else
                updated++;
        }

        var removed = 0;
        if (tracking is not null)
        {
            foreach (var id in tracking.DocumentIds.Where(id => !seen.Contains(id)).ToArray())
            {
                await tracking.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
                removed++;
            }
        }

        return new KnowledgeSyncResult(added, updated, unchanged, removed);
    }

    // Everything that changes the chunks or their labels is part of the hash, so changing the chunk size
    // or renaming a file embeds the document again.
    private string ContentHash(KnowledgeDocument document)
    {
        var bytes = Encoding.UTF8.GetBytes($"{_chunking.MaxChunkCharacters}\n{document.Name}\n{document.Text}");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>Removes a document from the index.</summary>
    public Task RemoveAsync(string documentId, CancellationToken cancellationToken = default)
        => _index.DeleteAsync(documentId, cancellationToken);
}

/// <summary>What <see cref="KnowledgeIngestor.SyncAsync"/> did.</summary>
public sealed record KnowledgeSyncResult(int Added, int Updated, int Unchanged, int Removed);
