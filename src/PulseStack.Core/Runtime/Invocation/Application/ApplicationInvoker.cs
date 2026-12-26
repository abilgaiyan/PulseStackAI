using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Realization.Application;

namespace PulseStack.Core.Runtime.Invocation.Application;

/// <summary>
/// Coordinates portable invocation of a realized application through the existing workflow runtime.
/// </summary>
internal sealed class ApplicationInvoker : IApplicationInvoker, IStreamingApplicationInvoker
{
    private const string ExpectedReleaseTransition = "Active -> Idle";

    private readonly IWorkflowRuntime _workflowRuntime;
    private readonly ApplicationInvocationCoordinationAuthority _coordinationAuthority;
    private readonly IApplicationInvocationReleaseInvariantReporter _releaseInvariantReporter;

    public ApplicationInvoker(
        IWorkflowRuntime workflowRuntime,
        ApplicationInvocationCoordinationAuthority coordinationAuthority)
        : this(
            workflowRuntime,
            coordinationAuthority,
            NullApplicationInvocationReleaseInvariantReporter.Instance)
    {
    }

    internal ApplicationInvoker(
        IWorkflowRuntime workflowRuntime,
        ApplicationInvocationCoordinationAuthority coordinationAuthority,
        IApplicationInvocationReleaseInvariantReporter releaseInvariantReporter)
    {
        ArgumentNullException.ThrowIfNull(workflowRuntime);
        ArgumentNullException.ThrowIfNull(coordinationAuthority);
        ArgumentNullException.ThrowIfNull(releaseInvariantReporter);

        _workflowRuntime = workflowRuntime;
        _coordinationAuthority = coordinationAuthority;
        _releaseInvariantReporter = releaseInvariantReporter;
    }

    public async Task<ApplicationInvocationResult> InvokeAsync(
        RealizedApplication application,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        if (!_coordinationAuthority.TryAcquire(application, out var ownership))
        {
            throw new InvalidOperationException(
                "The realized application already has an active invocation.");
        }

        ApplicationInvocationResult? result = null;
        Exception? primaryFailure = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var context = ApplicationInvocationContextProjector.Project(request);
            var executionResult = await _workflowRuntime
                .ExecuteAsync(application.Workflow, context, cancellationToken)
                .ConfigureAwait(false);

            result = ApplicationInvocationResultProjector.Project(
                application,
                executionResult);
        }
        catch (Exception exception)
        {
            primaryFailure = exception;
        }

        var release = ownership!.Release();
        Exception? releaseInvariantFailure = null;

        if (!release.Released)
        {
            releaseInvariantFailure = CreateReleaseInvariantFailure(release.ObservedState);
        }

        if (primaryFailure is not null)
        {
            if (releaseInvariantFailure is not null)
            {
                ReportSecondaryReleaseInvariant(
                    application,
                    release.ObservedState,
                    releaseInvariantFailure);
            }

            ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        }

        if (releaseInvariantFailure is not null)
        {
            ExceptionDispatchInfo.Capture(releaseInvariantFailure).Throw();
        }

        return result!;
    }

    public async IAsyncEnumerable<WorkflowProgressEvent> InvokeStreamAsync(
        RealizedApplication application,
        ApplicationInvocationRequest request,
        WorkflowStreamOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        cancellationToken.ThrowIfCancellationRequested();

        if (!_coordinationAuthority.TryAcquire(application, out var ownership))
        {
            throw new InvalidOperationException(
                "The realized application already has an active invocation.");
        }

        Exception? primaryFailure = null;
        var finished = false;

        try
        {
            var context = ApplicationInvocationContextProjector.Project(request);
            await using var enumerator = _workflowRuntime
                .ExecuteStreamAsync(application.Workflow, context, options, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    primaryFailure = exception;
                    break;
                }

                if (!hasNext)
                {
                    break;
                }

                yield return enumerator.Current;
            }

            finished = true;
        }
        finally
        {
            var release = ownership!.Release();

            if (!release.Released)
            {
                var releaseInvariantFailure = CreateReleaseInvariantFailure(release.ObservedState);

                // Throw only when the stream otherwise completed cleanly; after a failure or an
                // early stop the primary outcome wins, as in InvokeAsync.
                if (finished && primaryFailure is null)
                {
                    ExceptionDispatchInfo.Capture(releaseInvariantFailure).Throw();
                }

                ReportSecondaryReleaseInvariant(application, release.ObservedState, releaseInvariantFailure);
            }
        }

        if (primaryFailure is not null)
        {
            ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        }
    }

    private static InvalidOperationException CreateReleaseInvariantFailure(int observedState) =>
        new(
            $"Application invocation coordination release invariant violated: " +
            $"expected {ExpectedReleaseTransition} but observed state {observedState}.");

    private void ReportSecondaryReleaseInvariant(
        RealizedApplication application,
        int observedState,
        Exception failure)
    {
        var diagnostic = new ApplicationInvocationReleaseInvariantDiagnostic(
            ApplicationInvocationCoordinationFailureKind.ReleaseInvariantViolation,
            ExpectedReleaseTransition,
            observedState,
            application.Project,
            application.EntryWorkflow,
            failure);

        try
        {
            _releaseInvariantReporter.Report(diagnostic);
        }
        catch
        {
            // Secondary diagnostics must never replace the admitted invocation's
            // already-primary exception or cancellation.
        }
    }
}
