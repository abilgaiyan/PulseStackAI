namespace PulseStack.Knowledge;

/// <summary>Declares where a knowledge source gets its documents and how it searches them.</summary>
public sealed class PulseStackKnowledgeBuilder
{
    private readonly List<Func<CancellationToken, Task<IReadOnlyList<KnowledgeDocument>>>> _loaders = [];

    internal PulseStackKnowledgeBuilder(string name) => Name = name;

    internal string Name { get; }

    internal int ResultCount { get; private set; } = new VectorKnowledgeSourceOptions().TopK;

    internal double Score { get; private set; }

    internal int Bytes { get; private set; } = new VectorKnowledgeSourceOptions().MaxBytes;

    internal int ChunkCharacters { get; private set; } = new ChunkingOptions().MaxChunkCharacters;

    internal string? EmbeddingProvider { get; private set; }

    internal string? EmbeddingModel { get; private set; }

    internal Func<IServiceProvider, IKnowledgeStore>? StoreFactory { get; private set; }

    internal bool RebuildOnModelChange { get; private set; }

    internal List<string> Directories { get; } = [];

    internal IReadOnlyList<Func<CancellationToken, Task<IReadOnlyList<KnowledgeDocument>>>> Loaders => _loaders;

    /// <summary>
    /// Reads every file in <paramref name="directory"/> that matches <paramref name="searchPattern"/>,
    /// including subdirectories unless <paramref name="recursive"/> is false. Files are read the first
    /// time an agent needs the knowledge. A missing directory is reported when the knowledge is first
    /// set up, with its path in the message, rather than as a failed agent step.
    /// Passages are labelled with the file's path relative to the directory.
    /// </summary>
    public PulseStackKnowledgeBuilder FromFiles(string directory, string searchPattern = "*.md", bool recursive = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(searchPattern);

        Directories.Add(Path.GetFullPath(directory));

        _loaders.Add(async cancellationToken =>
        {
            var full = Path.GetFullPath(directory);

            var documents = new List<KnowledgeDocument>();
            var files = Directory
                .EnumerateFiles(full, searchPattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Order(StringComparer.Ordinal);

            foreach (var file in files)
            {
                var text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                documents.Add(new KnowledgeDocument(file, Path.GetRelativePath(full, file).Replace('\\', '/'), text));
            }

            return documents;
        });

        return this;
    }

    /// <summary>Adds one document from text, for small fixed references and for tests.</summary>
    public PulseStackKnowledgeBuilder FromText(string id, string text, string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(text);

        var document = new KnowledgeDocument(id, name ?? id, text);
        _loaders.Add(_ => Task.FromResult<IReadOnlyList<KnowledgeDocument>>([document]));
        return this;
    }

    /// <summary>
    /// Embeds with a provider's embedding model, for example <c>Embeddings("OpenAI", "text-embedding-3-small")</c>
    /// or <c>Embeddings("Ollama", "nomic-embed-text")</c>. The provider must be registered, for example with
    /// <c>UseOpenAI</c>. Without this, an <c>IEmbeddingGenerator</c> registered in the service collection is used.
    /// </summary>
    public PulseStackKnowledgeBuilder Embeddings(string provider, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        EmbeddingProvider = provider;
        EmbeddingModel = model;
        return this;
    }

    /// <summary>
    /// Saves the chunks and embeddings to <paramref name="store"/>, so they survive a restart. After a restart
    /// only new or changed documents are embedded, and documents that are gone are removed. Use
    /// <see cref="JsonFileKnowledgeStore"/>, or implement <see cref="IKnowledgeStore"/> for a database.
    /// Without a store everything stays in memory and is embedded again after each restart.
    /// </summary>
    public PulseStackKnowledgeBuilder Store(IKnowledgeStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        StoreFactory = _ => store;
        return this;
    }

    /// <summary>Saves to a store created from the service provider, for stores that need injected services.</summary>
    public PulseStackKnowledgeBuilder Store(Func<IServiceProvider, IKnowledgeStore> create)
    {
        ArgumentNullException.ThrowIfNull(create);

        StoreFactory = create;
        return this;
    }

    /// <summary>
    /// When the embedding model differs from the one the store was made with, clears the store and embeds
    /// everything again. Without this, a model change fails with a message, so a costly rebuild is never a surprise.
    /// </summary>
    public PulseStackKnowledgeBuilder RebuildWhenModelChanges()
    {
        RebuildOnModelChange = true;
        return this;
    }

    /// <summary>The most passages added to the prompt. Defaults to 4.</summary>
    public PulseStackKnowledgeBuilder TopK(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        ResultCount = count;
        return this;
    }

    /// <summary>Drops passages whose cosine similarity is below <paramref name="score"/>. Defaults to 0.</summary>
    public PulseStackKnowledgeBuilder MinScore(double score)
    {
        Score = score;
        return this;
    }

    /// <summary>The most UTF-8 bytes added to the prompt. Defaults to 32 KB.</summary>
    public PulseStackKnowledgeBuilder MaxBytes(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bytes, 1);

        Bytes = bytes;
        return this;
    }

    /// <summary>The longest chunk of a document, in characters. Defaults to 1000.</summary>
    public PulseStackKnowledgeBuilder ChunkSize(int characters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(characters, 1);

        ChunkCharacters = characters;
        return this;
    }
}
