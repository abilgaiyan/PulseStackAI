using Microsoft.Extensions.AI;

namespace PulseStack.Abstractions.Runtime.Usage;

/// <summary>
/// Extracts provider-reported monetary evidence from a chat response.
/// Implementations return null for unsupported providers or unavailable or invalid evidence.
/// Extraction must not perform network requests or estimate cost from token counts.
/// </summary>
public interface IReportedCostExtractor
{
    /// <summary>
    /// Returns normalized provider-reported cost, including an explicit zero when reported.
    /// Token usage is not required for monetary evidence to be available.
    /// </summary>
    AICost? Extract(ChatResponse response, UsageExtractionContext context);
}
