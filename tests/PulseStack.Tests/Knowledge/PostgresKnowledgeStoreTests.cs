using Npgsql;
using PulseStack.Knowledge;
using PulseStack.Knowledge.Postgres;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class PostgresKnowledgeStoreTests
{
    // Set to a PostgreSQL connection string to run the database test, for example
    // "Host=localhost;Username=postgres;Password=postgres;Database=postgres".
    private const string ConnectionVariable = "PULSESTACK_TEST_POSTGRES";

    private static NpgsqlDataSource NeverConnected() => NpgsqlDataSource.Create("Host=localhost;Database=none");

    [Theory]
    [InlineData("bad name")]
    [InlineData("drop;table")]
    [InlineData("quote\"d")]
    [InlineData("1starts_with_digit")]
    [InlineData("")]
    public void Table_prefixes_that_are_not_plain_names_are_rejected(string prefix)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new PostgresKnowledgeStore(NeverConnected(), new PostgresKnowledgeStoreOptions { TablePrefix = prefix }));

        Assert.Contains("not a usable name", exception.Message);
    }

    [Fact]
    public void A_schema_that_is_not_a_plain_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new PostgresKnowledgeStore(NeverConnected(), new PostgresKnowledgeStoreOptions { Schema = "public; --" }));
    }

    [Fact]
    public void Plain_names_are_accepted_without_connecting()
    {
        var store = new PostgresKnowledgeStore(
            NeverConnected(),
            new PostgresKnowledgeStoreOptions { Schema = "knowledge", TablePrefix = "support_faq" });

        Assert.NotNull(store);
    }

    [Fact]
    public async Task A_real_database_keeps_documents_across_connections()
    {
        // Runs only when a database is given, so ordinary builds need none.
        var connection = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connection))
            return;

        var options = new PostgresKnowledgeStoreOptions { TablePrefix = "pst_" + Guid.NewGuid().ToString("N")[..8] };
        var store = new PostgresKnowledgeStore(connection, options);
        try
        {
            Assert.Null((await store.LoadAsync()).EmbeddingModel);

            await store.SaveEmbeddingModelAsync("test/model-a");
            await store.SaveDocumentAsync(new StoredDocument("a", "hash-1", [new IndexedChunk(0, "a > H", "hello", new float[] { 1, 2, 3 })]));
            await store.SaveDocumentAsync(new StoredDocument("a", "hash-2", [
                new IndexedChunk(0, "a > H", "hello again", new float[] { 4, 5, 6 }),
                new IndexedChunk(1, "a > I", "more", new float[] { 7, 8, 9 })]));
            await store.SaveDocumentAsync(new StoredDocument("b", "hash-b", [new IndexedChunk(0, "b", "other", new float[] { 1, 0, 0 })]));
            await store.DeleteDocumentAsync("b");

            var loaded = await new PostgresKnowledgeStore(connection, options).LoadAsync();

            Assert.Equal("test/model-a", loaded.EmbeddingModel);
            var document = Assert.Single(loaded.Documents);
            Assert.Equal("a", document.Id);
            Assert.Equal("hash-2", document.ContentHash);
            Assert.Equal(2, document.Chunks.Count);
            Assert.Equal("more", document.Chunks[1].Text);
            Assert.Equal(new float[] { 7, 8, 9 }, document.Chunks[1].Vector.ToArray());

            await store.ClearAsync();
            var cleared = await store.LoadAsync();
            Assert.Empty(cleared.Documents);
            Assert.Null(cleared.EmbeddingModel);
        }
        finally
        {
            await using var source = NpgsqlDataSource.Create(connection);
            await using var drop = source.CreateCommand(
                $"DROP TABLE IF EXISTS public.\"{options.TablePrefix}_chunks\", public.\"{options.TablePrefix}_documents\", public.\"{options.TablePrefix}_meta\"");
            await drop.ExecuteNonQueryAsync();
        }
    }
}
