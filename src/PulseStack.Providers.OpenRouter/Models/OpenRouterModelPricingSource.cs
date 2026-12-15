using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Providers.OpenRouter.Options;

namespace PulseStack.Providers.OpenRouter.Models;

/// <summary>Discovers basic token pricing from the OpenRouter models endpoint.</summary>
public sealed class OpenRouterModelPricingSource(
    HttpClient httpClient,
    IOptions<OpenRouterOptions> options) : IModelPricingSource
{
    private static readonly HttpClient SharedHttpClient = new();

    /// <summary>Creates a source using a shared provider HTTP client.</summary>
    public OpenRouterModelPricingSource(IOptions<OpenRouterOptions> options)
        : this(SharedHttpClient, options)
    {
    }

    private readonly HttpClient _httpClient =
        httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly OpenRouterOptions _options =
        (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public string Provider => "OpenRouter";

    public bool IsRefreshEnabled =>
        _options.Pricing.Mode == ModelPricingMode.Automatic ||
        _options.AvailableModels.Any(model =>
            !string.IsNullOrWhiteSpace(model) &&
            !string.Equals(model, _options.Model, StringComparison.OrdinalIgnoreCase));

    public async Task<IReadOnlyCollection<ModelPricing>> GetPricingAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var endpoint = new Uri(_options.Endpoint.TrimEnd('/') + "/models", UriKind.Absolute);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
            throw new JsonException("OpenRouter pricing response requires a data array.");

        var prices = new List<ModelPricing>();
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in data.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(id.GetString()) ||
                !item.TryGetProperty("pricing", out var pricing) ||
                pricing.ValueKind != JsonValueKind.Object ||
                !TryReadRate(pricing, "prompt", out var input) ||
                !TryReadRate(pricing, "completion", out var output))
                continue;

            var model = id.GetString()!;
            if (!identities.Add(model))
                throw new JsonException("OpenRouter pricing response contains duplicate model identities.");

            prices.Add(new ModelPricing
            {
                Provider = Provider,
                Model = model,
                InputPricePerMillionTokens = input,
                OutputPricePerMillionTokens = output,
                IsPartial = HasAdditionalPricing(pricing),
                Currency = "USD"
            });
        }

        if (data.GetArrayLength() > 0 && prices.Count == 0)
            throw new JsonException("OpenRouter pricing response contains no usable token rates.");

        return prices.AsReadOnly();
    }

    private static bool HasAdditionalPricing(JsonElement pricing)
    {
        foreach (var property in pricing.EnumerateObject())
        {
            if (property.Name is "prompt" or "completion")
                continue;

            // Unknown or nonzero additional rates cannot establish complete coverage.
            if (!TryReadRate(pricing, property.Name, out var rate) || rate != 0m)
                return true;
        }

        return false;
    }

    private static bool TryReadRate(JsonElement pricing, string name, out decimal normalized)
    {
        normalized = 0m;
        if (!pricing.TryGetProperty(name, out var value))
            return false;

        decimal rate;
        if (value.ValueKind == JsonValueKind.String)
        {
            if (!decimal.TryParse(value.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out rate))
                return false;
        }
        else if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out rate))
        {
            return false;
        }

        if (rate < 0m || rate > decimal.MaxValue / 1_000_000m)
            return false;

        normalized = rate * 1_000_000m;
        return true;
    }
}
