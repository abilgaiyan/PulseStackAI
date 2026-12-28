using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Knowledge;

namespace PulseStack.Knowledge;

/// <summary>
/// Loads and embeds its documents the first time it is asked for passages, then searches them. A failed
/// attempt is not remembered, so the next query tries again.
/// </summary>
internal sealed class IngestingKnowledgeSource : IKnowledgeSource
{
    private readonly KnowledgeIngestor _ingestor;
    private readonly VectorKnowledgeSource _source;
    private readonly IReadOnlyList<Func<CancellationToken, Task<IReadOnlyList<KnowledgeDocument>>>> _loaders;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ingested;

    internal IngestingKnowledgeSource(
        string name,
        IEmbeddingGenerator<string, Embedding<float>> embeddings,
        IReadOnlyList<Func<CancellationToken, Task<IReadOnlyList<KnowledgeDocument>>>> loaders,
        VectorKnowledgeSourceOptions options,
        ChunkingOptions chunking,
        IKnowledgeIndex? index = null)
    {
        index ??= new InMemoryKnowledgeIndex();
        _ingestor = new KnowledgeIngestor(embeddings, index, chunking);
        _source = new VectorKnowledgeSource(name, embeddings, index, options);
        _loaders = loaders;
    }

    public string Name => _source.Name;

    public async Task<KnowledgeResult> RetrieveAsync(KnowledgeQuery query, CancellationToken cancellationToken = default)
    {
        await EnsureIngestedAsync(cancellationToken).ConfigureAwait(false);
        return await _source.RetrieveAsync(query, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureIngestedAsync(CancellationToken cancellationToken)
    {
        if (_ingested)
            return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_ingested)
                return;

            var documents = new List<KnowledgeDocument>();
            foreach (var load in _loaders)
                documents.AddRange(await load(cancellationToken).ConfigureAwait(false));

            await _ingestor.SyncAsync(documents, cancellationToken).ConfigureAwait(false);

            _ingested = true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
