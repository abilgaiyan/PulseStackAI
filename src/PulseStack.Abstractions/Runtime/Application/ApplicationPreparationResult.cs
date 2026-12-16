using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Realization.Application;

namespace PulseStack.Abstractions.Runtime.Application;

/// <summary>
/// Represents the terminal non-exceptional outcome of preparing a persisted
/// Project for explicit invocation, preserving the authoritative stage result
/// or the exact realized application.
/// </summary>
public abstract class ApplicationPreparationResult
{
    private ApplicationPreparationResult()
    {
    }

    public sealed class LoadOutcome : ApplicationPreparationResult
    {
        public LoadOutcome(AIAssetGraphLoadResult result)
        {
            ArgumentNullException.ThrowIfNull(result);

            if (result is AIAssetGraphLoadResult.Success)
            {
                throw new ArgumentException(
                    "A successful graph-load result cannot be a terminal load outcome.",
                    nameof(result));
            }

            Result = result;
        }

        public AIAssetGraphLoadResult Result { get; }
    }

    public sealed class RealizationOutcome : ApplicationPreparationResult
    {
        public RealizationOutcome(ApplicationRealizationResult result)
        {
            ArgumentNullException.ThrowIfNull(result);

            if (result is ApplicationRealizationResult.Success)
            {
                throw new ArgumentException(
                    "A successful realization result cannot be a terminal realization outcome.",
                    nameof(result));
            }

            Result = result;
        }

        public ApplicationRealizationResult Result { get; }
    }

    public sealed class Success : ApplicationPreparationResult
    {
        public Success(RealizedApplication application)
        {
            ArgumentNullException.ThrowIfNull(application);
            Application = application;
        }

        /// <summary>
        /// The exact realized instance, which must be used within the lifetime
        /// of the service provider and preparation scope with the matching
        /// invocation authority.
        /// </summary>
        public RealizedApplication Application { get; }
    }
}
