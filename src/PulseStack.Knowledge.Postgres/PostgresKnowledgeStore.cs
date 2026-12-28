using System.Text.RegularExpressions;
using Npgsql;

namespace PulseStack.Knowledge.Postgres;

/// <summary>Names of the PostgreSQL tables used by <see cref="PostgresKnowledgeStore"/>.</summary>
public sealed record PostgresKnowledgeStoreOptions
{
    /// <summary>The schema holding the tables. Defaults to <c>public</c>. It must already exist.</summary>
    public string Schema { get; init; } = "public";

    /// <summary>
    /// Prefix of the three tables <c>{prefix}_documents</c>, <c>{prefix}_chunks</c> and <c>{prefix}_meta</c>.
    /// Defaults to <c>pulsestack_knowledge</c>. Give each knowledge source its own prefix.
    /// </summary>
    public string TablePrefix { get; init; } = "pulsestack_knowledge";

    /// <summary>Creates the tables when they do not exist. Defaults to true.</summary>
    public bool CreateTables { get; init; } = true;
}

/// <summary>
/// Saves knowledge in PostgreSQL, in three plain tables (no extension needed). Vectors are stored as
/// <c>bytea</c> and searched in memory after loading, so this suits thousands of chunks. It is also the
/// example to copy for SQL Server, Oracle or any other database: only the SQL text and parameter types differ.
/// </summary>
public sealed class PostgresKnowledgeStore : IKnowledgeStore
{
    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]{0,40}$", RegexOptions.Compiled);

    private readonly NpgsqlDataSource _dataSource;
    private readonly bool _createTables;
    private readonly string _documents;
    private readonly string _chunks;
    private readonly string _meta;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private bool _schemaReady;

    /// <param name="dataSource">An existing data source, usually the application's own.</param>
    public PostgresKnowledgeStore(NpgsqlDataSource dataSource, PostgresKnowledgeStoreOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        options ??= new PostgresKnowledgeStoreOptions();
        _dataSource = dataSource;
        _createTables = options.CreateTables;

        var schema = Quote(options.Schema, nameof(options.Schema));
        var prefix = options.TablePrefix;
        Quote(prefix, nameof(options.TablePrefix));
        _documents = $"{schema}.{Quote(prefix + "_documents", nameof(options.TablePrefix))}";
        _chunks = $"{schema}.{Quote(prefix + "_chunks", nameof(options.TablePrefix))}";
        _meta = $"{schema}.{Quote(prefix + "_meta", nameof(options.TablePrefix))}";
    }

    /// <param name="connectionString">A PostgreSQL connection string. The store owns the connection pool it creates.</param>
    public PostgresKnowledgeStore(string connectionString, PostgresKnowledgeStoreOptions? options = null)
        : this(NpgsqlDataSource.Create(connectionString), options)
    {
    }

    public async Task<KnowledgeStoreContents> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        string? model = null;
        await using (var command = new NpgsqlCommand($"SELECT value FROM {_meta} WHERE key = 'embedding_model'", connection))
        {
            model = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }

        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand($"SELECT id, content_hash FROM {_documents}", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                hashes[reader.GetString(0)] = reader.GetString(1);
        }

        var chunks = hashes.Keys.ToDictionary(id => id, _ => new List<IndexedChunk>(), StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(
                         $"SELECT document_id, ordinal, label, content, vector FROM {_chunks} ORDER BY document_id, ordinal",
                         connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!chunks.TryGetValue(reader.GetString(0), out var list))
                    continue;

                list.Add(new IndexedChunk(
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    DecodeVector((byte[])reader[4])));
            }
        }

        var documents = hashes
            .Select(pair => new StoredDocument(pair.Key, pair.Value, chunks[pair.Key]))
            .ToArray();

        return new KnowledgeStoreContents(model, documents);
    }

    public async Task SaveDocumentAsync(StoredDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var command = new NpgsqlCommand(
                         $"""
                          INSERT INTO {_documents} (id, content_hash) VALUES (@id, @hash)
                          ON CONFLICT (id) DO UPDATE SET content_hash = EXCLUDED.content_hash
                          """,
                         connection, transaction))
        {
            command.Parameters.AddWithValue("id", document.Id);
            command.Parameters.AddWithValue("hash", document.ContentHash);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var command = new NpgsqlCommand($"DELETE FROM {_chunks} WHERE document_id = @id", connection, transaction))
        {
            command.Parameters.AddWithValue("id", document.Id);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var chunk in document.Chunks)
        {
            await using var command = new NpgsqlCommand(
                $"INSERT INTO {_chunks} (document_id, ordinal, label, content, vector) VALUES (@id, @ordinal, @label, @content, @vector)",
                connection, transaction);
            command.Parameters.AddWithValue("id", document.Id);
            command.Parameters.AddWithValue("ordinal", chunk.Ordinal);
            command.Parameters.AddWithValue("label", chunk.Label);
            command.Parameters.AddWithValue("content", chunk.Text);
            command.Parameters.AddWithValue("vector", EncodeVector(chunk.Vector.Span));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var table in new[] { _chunks, _documents })
        {
            await using var command = new NpgsqlCommand(
                $"DELETE FROM {table} WHERE {(table == _chunks ? "document_id" : "id")} = @id", connection, transaction);
            command.Parameters.AddWithValue("id", documentId);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveEmbeddingModelAsync(string embeddingModel, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            $"""
             INSERT INTO {_meta} (key, value) VALUES ('embedding_model', @value)
             ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value
             """,
            connection);
        command.Parameters.AddWithValue("value", embeddingModel);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            $"DELETE FROM {_chunks}; DELETE FROM {_documents}; DELETE FROM {_meta};", connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureTablesAsync(connection, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task EnsureTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (_schemaReady || !_createTables)
            return;

        await _schemaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_schemaReady)
                return;

            await using var command = new NpgsqlCommand(
                $"""
                 CREATE TABLE IF NOT EXISTS {_documents} (
                     id           text PRIMARY KEY,
                     content_hash text NOT NULL
                 );
                 CREATE TABLE IF NOT EXISTS {_chunks} (
                     document_id text    NOT NULL,
                     ordinal     integer NOT NULL,
                     label       text    NOT NULL,
                     content     text    NOT NULL,
                     vector      bytea   NOT NULL,
                     PRIMARY KEY (document_id, ordinal)
                 );
                 CREATE TABLE IF NOT EXISTS {_meta} (
                     key   text PRIMARY KEY,
                     value text NOT NULL
                 );
                 """,
                connection);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    internal static string Quote(string name, string parameter)
    {
        if (string.IsNullOrEmpty(name) || !Identifier.IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a usable name. Use letters, digits and underscores, starting with a letter or underscore.",
                parameter);
        }

        return "\"" + name + "\"";
    }

    internal static byte[] EncodeVector(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * sizeof(float)), vector[i]);

        return bytes;
    }

    internal static float[] DecodeVector(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            vector[i] = BitConverter.ToSingle(bytes, i * sizeof(float));

        return vector;
    }
}
