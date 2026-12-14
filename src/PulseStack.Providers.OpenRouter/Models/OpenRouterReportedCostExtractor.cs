using System.ClientModel.Primitives;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Providers.OpenRouter.Models;

public sealed class OpenRouterReportedCostExtractor : IReportedCostExtractor
{
    public AICost? Extract(ChatResponse response, UsageExtractionContext context)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(context);

        if (!string.Equals(context.Provider, "OpenRouter", StringComparison.OrdinalIgnoreCase)
            || response.RawRepresentation is not ChatCompletion completion)
            return null;

        using var document = JsonDocument.Parse(
            ModelReaderWriter.Write(completion, ModelReaderWriterOptions.Json).ToMemory());
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("usage", out var usage)
            || usage.ValueKind != JsonValueKind.Object
            || !usage.TryGetProperty("cost", out var cost)
            || cost.ValueKind != JsonValueKind.Number
            || !cost.TryGetDecimal(out var amount)
            || amount < 0m)
            return null;

        return new AICost
        {
            Source = AICostSource.ProviderReported,
            ReportedTotalCost = amount,
            Currency = "USD"
        };
    }
}
