using System.Text;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Knowledge;

namespace PulseStack.Knowledge;

/// <summary>Limits for <see cref="VectorKnowledgeSource"/>.</summary>
public sealed record VectorKnowledgeSourceOptions
{
    /// <summary>The most passages returned for one query. Defaults to 4.</summary>
    public int TopK { get; init; } = 4;

    /// <summary>Passages scoring below this cosine similarity are dropped. Defaults to 0, which keeps every passage.</summary>
    public double MinScore { get; init; }

    /// <summary>
    /// The most UTF-8 bytes returned for one query, labels included. Kept below the runtime's own cap
    /// (64 KB by default), which fails the run when exceeded. Defaults to 32 KB.
    /// </summary>
    public int MaxBytes { get; init; } = 32 * 1024;
}

/// <summary>
/// An <see cref="IKnowledgeSource"/> that embeds the query, finds the closest passages in an
/// <see cref="IKnowledgeIndex"/> and returns them, each labelled with where it came from.
/// </summary>
public sealed class VectorKnowledgeSource : IKnowledgeSource
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddings;
    private readonly IKnowledgeIndex _index;
    private readonly VectorKnowledgeSourceOptions _options;

    public VectorKnowledgeSource(
        string name,
        IEmbeddingGenerator<string, Embedding<float>> embeddings,
        IKnowledgeIndex index,
        VectorKnowledgeSourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(embeddings);
        ArgumentNullException.ThrowIfNull(index);

        _options = options ?? new VectorKnowledgeSourceOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.TopK, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxBytes, 1, nameof(options));

        Name = name;
        _embeddings = embeddings;
        _index = index;
    }

    public string Name { get; }

    public async Task<KnowledgeResult> RetrieveAsync(KnowledgeQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.Text))
            return new KnowledgeResult();

        var embedded = await _embeddings.GenerateAsync([query.Text], cancellationToken: cancellationToken).ConfigureAwait(false);
        if (embedded.Count != 1)
            throw new InvalidOperationException("The embedding generator did not return one embedding for the query.");

        var hits = await _index.SearchAsync(embedded[0].Vector, _options.TopK, cancellationToken).ConfigureAwait(false);

        var items = new List<string>();
        var bytes = 0;

        foreach (var hit in hits)
        {
            if (hit.Score < _options.MinScore || string.IsNullOrWhiteSpace(hit.Text))
                continue;

            var item = $"[{hit.Label}]\n{hit.Text}";
            var count = Encoding.UTF8.GetByteCount(item);

            // Stop at the first passage that does not fit, so lower-ranked passages never displace a better one.
            if (bytes + count > _options.MaxBytes)
                break;

            bytes += count;
            items.Add(item);
        }

        return new KnowledgeResult { Items = items };
    }
}
