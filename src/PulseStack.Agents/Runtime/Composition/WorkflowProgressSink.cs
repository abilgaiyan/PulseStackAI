using System.Threading.Channels;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Agents.Runtime.Composition;

/// <summary>
/// Ambient sink for progress events of the streaming run on the current async flow.
/// Flows into Parallel branches; absent (and free) for plain ExecuteAsync runs.
/// </summary>
internal static class WorkflowProgressSink
{
    private sealed record StepFrame(string Name, string? Parent);

    private static readonly AsyncLocal<ChannelWriter<WorkflowProgressEvent>?> Current = new();
    private static readonly AsyncLocal<StepFrame?> Frame = new();
    private static readonly AsyncLocal<bool> TextDeltas = new();
    private static readonly AsyncLocal<int> AttemptNumber = new();

    public static IDisposable Begin(ChannelWriter<WorkflowProgressEvent> writer, WorkflowStreamOptions options)
    {
        Current.Value = writer;
        TextDeltas.Value = options.IncludeTextDeltas;
        return new Scope();
    }

    /// <summary>The innermost running step: parent of steps started below it.</summary>
    public static string? CurrentParent => Frame.Value?.Name;

    public static string? CurrentStepName => Frame.Value?.Name;

    public static string? CurrentStepParent => Frame.Value?.Parent;

    public static bool IsActive => Current.Value is not null;

    /// <summary>True only inside a streaming run that asked for text deltas.</summary>
    public static bool TextDeltasRequested => Current.Value is not null && TextDeltas.Value && Frame.Value is not null;

    public static int Attempt => AttemptNumber.Value;

    public static ValueTask PublishAsync(
        WorkflowProgressEvent progress,
        CancellationToken cancellationToken)
        => Current.Value?.WriteAsync(progress, cancellationToken) ?? ValueTask.CompletedTask;

    /// <summary>Marks <paramref name="stepName"/> as the running step for this async flow.</summary>
    public static void EnterStep(string stepName)
    {
        Frame.Value = new StepFrame(stepName, Frame.Value?.Name);
        AttemptNumber.Value = 0;
    }

    public static void SetAttempt(int attempt) => AttemptNumber.Value = attempt;

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            Current.Value = null;
            TextDeltas.Value = false;
        }
    }
}
