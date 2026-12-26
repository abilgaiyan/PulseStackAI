using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Runtime.Application;
using System.Runtime.CompilerServices;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Agents.Runtime.Application;

/// <summary>
/// Coordinates one persisted Project application operation through the configured
/// preparation and invocation authorities.
/// </summary>
internal sealed class ApplicationOperation : IApplicationOperation, IStreamingApplicationOperation
{
    private readonly IApplicationPreparer _preparer;
    private readonly IApplicationInvoker _invoker;

    public ApplicationOperation(
        IApplicationPreparer preparer,
        IApplicationInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(preparer);
        ArgumentNullException.ThrowIfNull(invoker);

        _preparer = preparer;
        _invoker = invoker;
    }

    public async Task<ApplicationOperationResult> ExecuteAsync(
        AssetDefinitionKey projectKey,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        var preparationResult = await _preparer
            .PrepareAsync(projectKey, cancellationToken)
            .ConfigureAwait(false);

        switch (preparationResult)
        {
            case ApplicationPreparationResult.LoadOutcome loadOutcome:
                return new ApplicationOperationResult.LoadOutcome(loadOutcome.Result);

            case ApplicationPreparationResult.RealizationOutcome realizationOutcome:
                return new ApplicationOperationResult.RealizationOutcome(realizationOutcome.Result);

            case ApplicationPreparationResult.Success success:
                var invocationResult = await _invoker
                    .InvokeAsync(success.Application, request, cancellationToken)
                    .ConfigureAwait(false);

                return new ApplicationOperationResult.InvocationOutcome(invocationResult);

            default:
                throw new InvalidOperationException(
                    "The application preparer returned an invalid preparation result.");
        }
    }

    public async IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        AssetDefinitionKey projectKey,
        ApplicationInvocationRequest request,
        WorkflowStreamOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var preparationResult = await _preparer
            .PrepareAsync(projectKey, cancellationToken)
            .ConfigureAwait(false);

        switch (preparationResult)
        {
            case ApplicationPreparationResult.LoadOutcome loadOutcome:
                throw new ApplicationOperationException(
                    $"The application could not be loaded: {loadOutcome.Result}",
                    new ApplicationOperationResult.LoadOutcome(loadOutcome.Result));

            case ApplicationPreparationResult.RealizationOutcome realizationOutcome:
                throw new ApplicationOperationException(
                    $"The application could not be prepared: {realizationOutcome.Result}",
                    new ApplicationOperationResult.RealizationOutcome(realizationOutcome.Result));

            case ApplicationPreparationResult.Success success:
                if (_invoker is not IStreamingApplicationInvoker streamingInvoker)
                {
                    throw new NotSupportedException(
                        $"The configured application invoker '{_invoker.GetType().Name}' does not support streaming.");
                }

                await foreach (var progress in streamingInvoker
                    .InvokeStreamAsync(success.Application, request, options, cancellationToken)
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    yield return progress;
                }

                yield break;

            default:
                throw new InvalidOperationException(
                    "The application preparer returned an invalid preparation result.");
        }
    }
}
