using Microsoft.Extensions.AI;

namespace PulseStack.Tests.Knowledge;

/// <summary>
/// A deterministic bag-of-words embedder for tests: each lower-cased word adds to one bucket chosen
/// by a stable hash, so texts that share words have a high cosine similarity. It needs no model.
/// </summary>
internal sealed class HashingEmbeddingGenerator(int dimensions = 256) : IEmbeddingGenerator<string, Embedding<float>>
{
    public int Calls { get; private set; }

    public int TextsEmbedded { get; private set; }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        var embeddings = new List<Embedding<float>>();

        foreach (var value in values)
        {
            TextsEmbedded++;
            var vector = new float[dimensions];
            foreach (var word in value.ToLowerInvariant().Split(
                         [' ', '\n', '\r', '\t', '.', ',', '?', '!', ':', ';', '>', '[', ']', '#'],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                vector[(int)(Fnv(word) % (uint)dimensions)] += 1f;
            }

            embeddings.Add(new Embedding<float>(vector));
        }

        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static uint Fnv(string text)
    {
        var hash = 2166136261u;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return hash;
    }
}
