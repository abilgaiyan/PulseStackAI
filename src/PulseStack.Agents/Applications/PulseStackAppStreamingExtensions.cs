using System.Runtime.CompilerServices;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Agents.Applications;

public static class PulseStackAppStreamingExtensions
{
    /// <summary>
    /// Filters a progress stream down to the text of its <see cref="TextDeltaProgress"/> events.
    /// </summary>
    /// <remarks>
    /// This is the raw text: it includes the prose of intermediate tool turns, text from parallel
    /// branches interleaved, and text from attempts that were later discarded. A UI that needs
    /// more control should read the events themselves (they carry step, attempt and turn).
    /// </remarks>
    public static async IAsyncEnumerable<string> TextDeltas(
        this IAsyncEnumerable<WorkflowProgressEvent> progress,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        await foreach (var item in progress.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (item is TextDeltaProgress delta)
                yield return delta.Text;
        }
    }

    /// <summary>Runs the application and streams the model's text as it is generated.</summary>
    /// <remarks>See <see cref="TextDeltas"/> for what the text includes.</remarks>
    public static IAsyncEnumerable<string> StreamTextAsync(
        this IPulseStackApp app,
        string input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app
            .StreamAsync(input, new WorkflowStreamOptions { IncludeTextDeltas = true }, cancellationToken)
            .TextDeltas(cancellationToken);
    }
}
