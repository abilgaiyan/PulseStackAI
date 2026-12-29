using Microsoft.Extensions.AI;

namespace PulseStack.Support.Web;

/// <summary>
/// A tiny word-counting embedder so the sample runs without an API key. It only matches shared words, so
/// use a real embedding model (see Program.cs) for anything beyond trying the sample out.
/// </summary>
internal sealed class OfflineEmbeddings : IEmbeddingGenerator<string, Embedding<float>>
{
    private const int Dimensions = 256;

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var result = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var value in values)
        {
            var vector = new float[Dimensions];
            foreach (var word in value.ToLowerInvariant().Split(
                         [' ', '\n', '\r', '\t', '.', ',', '?', '!', ':', ';', '#'], StringSplitOptions.RemoveEmptyEntries))
            {
                vector[(int)(Hash(word) % Dimensions)] += 1f;
            }

            result.Add(new Embedding<float>(vector));
        }

        return Task.FromResult(result);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static uint Hash(string text)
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
