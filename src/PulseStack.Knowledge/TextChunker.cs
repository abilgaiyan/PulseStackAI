using System.Text;

namespace PulseStack.Knowledge;

/// <summary>Limits for <see cref="TextChunker"/>.</summary>
public sealed record ChunkingOptions
{
    /// <summary>The longest chunk, in characters. Defaults to 1000.</summary>
    public int MaxChunkCharacters { get; init; } = 1000;
}

/// <summary>One chunk of a document and the heading trail it sits under.</summary>
/// <param name="Heading">Markdown headings above the chunk, joined with " &gt; ". Empty before the first heading.</param>
/// <param name="Text">The chunk text.</param>
public sealed record TextChunk(string Heading, string Text);

/// <summary>
/// Splits text into chunks that follow its structure: a chunk never crosses a Markdown heading, and
/// paragraphs are packed together up to <see cref="ChunkingOptions.MaxChunkCharacters"/>. A paragraph
/// longer than the limit is split at whitespace.
/// </summary>
public static class TextChunker
{
    public static IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        var max = (options ?? new ChunkingOptions()).MaxChunkCharacters;
        if (max < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxChunkCharacters must be positive.");

        var chunks = new List<TextChunk>();
        var trail = new List<string>();
        var heading = string.Empty;
        var current = new StringBuilder();
        var paragraph = new List<string>();
        var inFence = false;

        void FlushCurrent()
        {
            if (current.Length > 0)
                chunks.Add(new TextChunk(heading, current.ToString()));
            current.Clear();
        }

        void AddParagraph()
        {
            if (paragraph.Count == 0)
                return;

            var joined = string.Join("\n", paragraph);
            paragraph.Clear();

            if (joined.Length > max)
            {
                FlushCurrent();
                foreach (var piece in Split(joined, max))
                    chunks.Add(new TextChunk(heading, piece));
                return;
            }

            if (current.Length > 0 && current.Length + 2 + joined.Length > max)
                FlushCurrent();

            if (current.Length > 0)
                current.Append("\n\n");
            current.Append(joined);
        }

        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.TrimEnd();
            var isFence = line.TrimStart().StartsWith("```", StringComparison.Ordinal);

            if (isFence)
                inFence = !inFence;

            if (!inFence && !isFence && TryReadHeading(line, out var level, out var title))
            {
                AddParagraph();
                FlushCurrent();

                while (trail.Count >= level)
                    trail.RemoveAt(trail.Count - 1);
                trail.Add(title);
                heading = string.Join(" > ", trail);
                continue;
            }

            if (!inFence && !isFence && string.IsNullOrWhiteSpace(line))
            {
                AddParagraph();
                continue;
            }

            paragraph.Add(line);
        }

        AddParagraph();
        FlushCurrent();
        return chunks;
    }

    private static bool TryReadHeading(string line, out int level, out string title)
    {
        level = 0;
        title = string.Empty;

        while (level < line.Length && level < 6 && line[level] == '#')
            level++;

        if (level == 0 || level >= line.Length || line[level] != ' ')
            return false;

        title = line[(level + 1)..].Trim();
        return title.Length > 0;
    }

    private static IEnumerable<string> Split(string text, int max)
    {
        var start = 0;
        while (start < text.Length)
        {
            if (text.Length - start <= max)
            {
                yield return text[start..].Trim();
                yield break;
            }

            var end = start + max;
            var cut = text.LastIndexOfAny([' ', '\n', '\t'], end - 1, end - start);
            if (cut <= start)
                cut = end;

            var piece = text[start..cut].Trim();
            if (piece.Length > 0)
                yield return piece;
            start = cut;
        }
    }
}
