using System.Threading.Channels;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Agents.Runtime.Composition;

/// <summary>
/// Ambient sink for progress events of the streaming run on the current async flow.
/// Flows into Parallel branches; absent (and free) for plain ExecuteAsync runs.
/// </summary>
internal static class WorkflowProgressSink
{
    private static readonly AsyncLocal<ChannelWriter<WorkflowProgressEvent>?> Current = new();
    private static readonly AsyncLocal<string?> Parent = new();

    public static IDisposable Begin(ChannelWriter<WorkflowProgressEvent> writer)
    {
        Current.Value = writer;
        return new Scope();
    }

    public static string? CurrentParent => Parent.Value;

    public static bool IsActive => Current.Value is not null;

    public static void Publish(WorkflowProgressEvent progress) => Current.Value?.TryWrite(progress);

    /// <summary>Marks <paramref name="stepName"/> as the parent of steps started below this call.</summary>
    public static void EnterStep(string stepName) => Parent.Value = stepName;

    private sealed class Scope : IDisposable
    {
        public void Dispose() => Current.Value = null;
    }
}
