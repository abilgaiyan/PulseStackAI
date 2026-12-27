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

        await _index.UpsertAsync(document.Id, indexed, cancellationToken).ConfigureAwait(false);
        return indexed.Length;
    }

    /// <summary>Removes a document from the index.</summary>
    public Task RemoveAsync(string documentId, CancellationToken cancellationToken = default)
        => _index.DeleteAsync(documentId, cancellationToken);
}
