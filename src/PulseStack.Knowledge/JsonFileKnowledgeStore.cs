using System.Text.Json;
using System.Text.Json.Serialization;

namespace PulseStack.Knowledge;

/// <summary>
/// Saves the knowledge in one JSON file. Vectors are stored compactly as base64. The whole file is
/// rewritten on every change (to a temporary file that then replaces it, so a crash leaves the old file),
/// which is fine for a few hundred documents. Use it for one running instance, and as the model for a
/// database store.
/// </summary>
public sealed class JsonFileKnowledgeStore : IKnowledgeStore
{
    private const int FormatVersion = 1;

    private sealed class FileModel
    {
        [JsonPropertyName("version")]
        public int Version { get; set; } = FormatVersion;

        [JsonPropertyName("embeddingModel")]
        public string? EmbeddingModel { get; set; }

        [JsonPropertyName("documents")]
        public List<DocumentModel> Documents { get; set; } = [];
    }

    private sealed class DocumentModel
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("hash")]
        public string Hash { get; set; } = string.Empty;

        [JsonPropertyName("chunks")]
        public List<ChunkModel> Chunks { get; set; } = [];
    }

    private sealed class ChunkModel
    {
        [JsonPropertyName("ordinal")]
        public int Ordinal { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("vector")]
        public string Vector { get; set; } = string.Empty;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private FileModel? _state;

    public JsonFileKnowledgeStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = Path.GetFullPath(path);
    }

    public async Task<KnowledgeStoreContents> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var documents = state.Documents
                .Select(d => new StoredDocument(
                    d.Id,
                    d.Hash,
                    d.Chunks
                        .Select(c => new IndexedChunk(c.Ordinal, c.Label, c.Text, DecodeVector(c.Vector)))
                        .ToArray()))
                .ToArray();

            return new KnowledgeStoreContents(state.EmbeddingModel, documents);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SaveDocumentAsync(StoredDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var model = new DocumentModel
        {
            Id = document.Id,
            Hash = document.ContentHash,
            Chunks = document.Chunks
                .Select(c => new ChunkModel
                {
                    Ordinal = c.Ordinal,
                    Label = c.Label,
                    Text = c.Text,
                    Vector = EncodeVector(c.Vector.Span)
                })
                .ToList()
        };

        return ChangeAsync(state =>
        {
            state.Documents.RemoveAll(d => string.Equals(d.Id, document.Id, StringComparison.Ordinal));
            state.Documents.Add(model);
        }, cancellationToken);
    }

    public Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);

        return ChangeAsync(
            state => state.Documents.RemoveAll(d => string.Equals(d.Id, documentId, StringComparison.Ordinal)),
            cancellationToken);
    }

    public Task SaveEmbeddingModelAsync(string embeddingModel, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);

        return ChangeAsync(state => state.EmbeddingModel = embeddingModel, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
        => ChangeAsync(state =>
        {
            state.Documents.Clear();
            state.EmbeddingModel = null;
        }, cancellationToken);

    private async Task ChangeAsync(Action<FileModel> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            change(state);
            await WriteAsync(state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<FileModel> EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
            return _state;

        if (!File.Exists(_path))
            return _state = new FileModel();

        FileModel? loaded;
        try
        {
            await using var stream = File.OpenRead(_path);
            loaded = await JsonSerializer.DeserializeAsync<FileModel>(stream, Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"The knowledge store file '{_path}' is not valid. Delete it to start again.", exception);
        }

        if (loaded is null || loaded.Version != FormatVersion)
        {
            throw new InvalidOperationException(
                $"The knowledge store file '{_path}' has format version {loaded?.Version.ToString() ?? "unknown"}; this version reads {FormatVersion}. " +
                "Delete it to start again.");
        }

        return _state = loaded;
    }

    private async Task WriteAsync(FileModel state, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = _path + ".tmp";
        await using (var stream = File.Create(temporary))
        {
            await JsonSerializer.SerializeAsync(stream, state, Json, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporary, _path, overwrite: true);
    }

    private static string EncodeVector(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * sizeof(float)), vector[i]);

        return Convert.ToBase64String(bytes);
    }

    private static float[] DecodeVector(string encoded)
    {
        var bytes = Convert.FromBase64String(encoded);
        var vector = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            vector[i] = BitConverter.ToSingle(bytes, i * sizeof(float));

        return vector;
    }
}
