using System.Text;
using PulseStack.Abstractions.Knowledge;
using PulseStack.Knowledge;
using Xunit;

namespace PulseStack.Tests.Knowledge;

public sealed class TextChunkerTests
{
    [Fact]
    public void Chunks_follow_headings_and_carry_the_heading_trail()
    {
        const string text = "Intro line.\n\n# Refunds\nRefunds take 5 days.\n\n## Late payments\nLate fees apply.\n\n# Shipping\nShips in 2 days.";

        var chunks = TextChunker.Chunk(text);

        Assert.Equal(
            [("", "Intro line."), ("Refunds", "Refunds take 5 days."), ("Refunds > Late payments", "Late fees apply."), ("Shipping", "Ships in 2 days.")],
            chunks.Select(c => (c.Heading, c.Text)).ToArray());
    }

    [Fact]
    public void A_sibling_heading_replaces_the_previous_one_at_its_level()
    {
        var chunks = TextChunker.Chunk("# A\n## B\nb text\n## C\nc text");

        Assert.Equal(["A > B", "A > C"], chunks.Select(c => c.Heading).ToArray());
    }

    [Fact]
    public void Paragraphs_are_packed_up_to_the_limit()
    {
        var chunks = TextChunker.Chunk("aaaa\n\nbbbb\n\ncccc", new ChunkingOptions { MaxChunkCharacters = 10 });

        Assert.Equal(["aaaa\n\nbbbb", "cccc"], chunks.Select(c => c.Text).ToArray());
    }

    [Fact]
    public void A_paragraph_longer_than_the_limit_is_split_at_whitespace()
    {
        var chunks = TextChunker.Chunk("one two three four five", new ChunkingOptions { MaxChunkCharacters = 10 });

        Assert.All(chunks, c => Assert.True(c.Text.Length <= 10, c.Text));
        Assert.Equal("one two three four five", string.Join(" ", chunks.Select(c => c.Text)));
    }

    [Fact]
    public void A_hash_inside_a_code_fence_is_not_a_heading()
    {
        var chunks = TextChunker.Chunk("# Setup\n```bash\n# install\ndotnet add package X\n```");

        var chunk = Assert.Single(chunks);
        Assert.Equal("Setup", chunk.Heading);
        Assert.Contains("# install", chunk.Text);
    }

    [Fact]
    public void Empty_text_has_no_chunks()
    {
        Assert.Empty(TextChunker.Chunk("  \n\n "));
    }
}

public sealed class KnowledgeRetrievalTests
{
    private const string Refunds =
        "# Refunds\nA refund is paid back to the original card within five business days.\n\n" +
        "## Late payments\nA late payment fee of two percent applies after thirty days.";

    private const string Shipping =
        "# Shipping\nOrders ship from the warehouse within two days. Tracking numbers arrive by email.";

    private static (HashingEmbeddingGenerator Embedder, InMemoryKnowledgeIndex Index, KnowledgeIngestor Ingestor) Create()
    {
        var embedder = new HashingEmbeddingGenerator();
        var index = new InMemoryKnowledgeIndex();
        return (embedder, index, new KnowledgeIngestor(embedder, index));
    }

    [Fact]
    public async Task A_question_retrieves_the_matching_passage_ahead_of_unrelated_ones()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("refunds.md", "refunds.md", Refunds));
        await ingestor.IngestAsync(new KnowledgeDocument("shipping.md", "shipping.md", Shipping));
        var source = new VectorKnowledgeSource("faq", embedder, index);

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "How are refunds paid back to my card?" });

        Assert.Contains("refunds.md > Refunds", result.Items.First());
        Assert.Contains("original card", result.Items.First());
    }

    [Fact]
    public async Task Passages_carry_their_file_and_heading()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("refunds.md", "refunds.md", Refunds));
        var source = new VectorKnowledgeSource("faq", embedder, index);

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "late payment fee" });

        Assert.StartsWith("[refunds.md > Refunds > Late payments]\n", result.Items.First());
    }

    [Fact]
    public async Task TopK_limits_the_number_of_passages()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("refunds.md", "refunds.md", Refunds));
        await ingestor.IngestAsync(new KnowledgeDocument("shipping.md", "shipping.md", Shipping));
        var source = new VectorKnowledgeSource("faq", embedder, index, new VectorKnowledgeSourceOptions { TopK = 1 });

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "refund card" });

        Assert.Single(result.Items);
    }

    [Fact]
    public async Task MinScore_drops_weak_matches()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("shipping.md", "shipping.md", Shipping));
        var source = new VectorKnowledgeSource("faq", embedder, index, new VectorKnowledgeSourceOptions { MinScore = 0.5 });

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "quarterly tax filing deadline" });

        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task The_byte_budget_is_respected_without_throwing()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("refunds.md", "refunds.md", Refunds));
        await ingestor.IngestAsync(new KnowledgeDocument("shipping.md", "shipping.md", Shipping));
        var source = new VectorKnowledgeSource("faq", embedder, index, new VectorKnowledgeSourceOptions { MaxBytes = 120 });

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "refund card days shipping warehouse" });

        Assert.True(result.Items.Sum(item => Encoding.UTF8.GetByteCount(item)) <= 120);
    }

    [Fact]
    public async Task Ingesting_an_id_again_replaces_its_old_chunks()
    {
        var (embedder, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("policy.md", "policy.md", "# Policy\nThe warranty lasts one year."));
        await ingestor.IngestAsync(new KnowledgeDocument("policy.md", "policy.md", "# Policy\nThe warranty lasts three years."));
        var source = new VectorKnowledgeSource("faq", embedder, index);

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "how long does the warranty last" });

        Assert.Equal(1, index.ChunkCount);
        Assert.Contains("three years", result.Items.Single());
        Assert.DoesNotContain("one year", result.Items.Single());
    }

    [Fact]
    public async Task A_document_with_no_text_removes_the_earlier_version()
    {
        var (_, index, ingestor) = Create();
        await ingestor.IngestAsync(new KnowledgeDocument("policy.md", "policy.md", "# Policy\nSome text."));

        var stored = await ingestor.IngestAsync(new KnowledgeDocument("policy.md", "policy.md", "  "));

        Assert.Equal(0, stored);
        Assert.Equal(0, index.ChunkCount);
    }

    [Fact]
    public async Task An_empty_query_returns_nothing_and_embeds_nothing()
    {
        var (embedder, index, _) = Create();
        var source = new VectorKnowledgeSource("faq", embedder, index);

        var result = await source.RetrieveAsync(new KnowledgeQuery { Text = "  " });

        Assert.Empty(result.Items);
        Assert.Equal(0, embedder.Calls);
    }

    [Fact]
    public async Task Search_fails_clearly_when_the_embedding_size_changed()
    {
        var index = new InMemoryKnowledgeIndex();
        await index.UpsertAsync("a", [new IndexedChunk(0, "a", "text", new float[] { 1, 0, 0 })]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => index.SearchAsync(new float[] { 1, 0 }, 1));

        Assert.Contains("ingest the documents again", exception.Message);
    }

    [Fact]
    public async Task The_source_reports_its_name()
    {
        var (embedder, index, _) = Create();

        Assert.Equal("faq", new VectorKnowledgeSource("faq", embedder, index).Name);
    }
}
