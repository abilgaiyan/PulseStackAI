using System.Collections.Concurrent;

namespace PulseStack.Knowledge;

/// <summary>
/// Keeps chunks in memory and searches them by cosine similarity. Everything is lost when the process
/// ends, so documents are embedded again on every start.
/// </summary>
public sealed class InMemoryKnowledgeIndex : IKnowledgeIndex
{
    private sealed record Entry(string Label, string Text, float[] Unit);

    private readonly ConcurrentDictionary<string, Entry[]> _documents = new(StringComparer.Ordinal);

    /// <summary>The number of chunks stored.</summary>
    public int ChunkCount => _documents.Values.Sum(entries => entries.Length);

    public Task UpsertAsync(string documentId, IReadOnlyList<IndexedChunk> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        ArgumentNullException.ThrowIfNull(chunks);
        cancellationToken.ThrowIfCancellationRequested();

        if (chunks.Count == 0)
        {
            _documents.TryRemove(documentId, out _);
            return Task.CompletedTask;
        }

        _documents[documentId] = chunks
            .OrderBy(chunk => chunk.Ordinal)
            .Select(chunk => new Entry(chunk.Label, chunk.Text, Normalize(chunk.Vector.Span)))
            .ToArray();

        return Task.CompletedTask;
    }

    public Task DeleteAsync(string documentId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        cancellationToken.ThrowIfCancellationRequested();

        _documents.TryRemove(documentId, out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<IndexSearchHit>> SearchAsync(
        ReadOnlyMemory<float> query,
        int top,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        cancellationToken.ThrowIfCancellationRequested();

        var unit = Normalize(query.Span);
        var hits = new List<IndexSearchHit>();

        foreach (var (documentId, entries) in _documents)
        {
            foreach (var entry in entries)
            {
                if (entry.Unit.Length != unit.Length)
                {
                    throw new InvalidOperationException(
                        $"The index holds {entry.Unit.Length}-dimensional embeddings but the query has {unit.Length}. " +
                        "The embedding model changed; ingest the documents again.");
                }

                var score = 0d;
                for (var i = 0; i < unit.Length; i++)
                    score += unit[i] * entry.Unit[i];

                hits.Add(new IndexSearchHit(documentId, entry.Label, entry.Text, score));
            }
        }

        IReadOnlyList<IndexSearchHit> best = hits
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.DocumentId, StringComparer.Ordinal)
            .Take(top)
            .ToArray();

        return Task.FromResult(best);
    }

    private static float[] Normalize(ReadOnlySpan<float> vector)
    {
        var length = 0d;
        foreach (var value in vector)
            length += (double)value * value;

        var result = vector.ToArray();
        if (length == 0)
            return result;

        var scale = (float)(1d / Math.Sqrt(length));
        for (var i = 0; i < result.Length; i++)
            result[i] *= scale;

        return result;
    }
}
