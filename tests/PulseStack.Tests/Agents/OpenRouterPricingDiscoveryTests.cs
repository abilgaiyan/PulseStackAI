using System.Net;
using System.Text.Json;
using PulseStack.Providers.OpenRouter.Models;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class OpenRouterPricingDiscoveryTests
{
    [Theory]
    [InlineData("https://example.invalid/api/v1", "offline-key")]
    [InlineData("https://example.invalid/api/v1/", "")]
    public async Task Discovery_normalizes_rates_and_constructs_request(string endpoint, string key)
    {
        using var handler = new Handler("""{"data":[{"id":"vendor/model","pricing":{"prompt":"1.25e-6","completion":0.00001}},{"id":"vendor/free","pricing":{"prompt":"0","completion":0}}]}""");
        using var http = new HttpClient(handler);
        var source = Create(http, endpoint, key);
        var prices = await source.GetPricingAsync();
        Assert.Equal(2, prices.Count);
        Assert.Equal("OpenRouter", source.Provider);
        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("https://example.invalid/api/v1/models", handler.Uri);
        Assert.Equal(key.Length == 0 ? null : "Bearer " + key, handler.Authorization);
        var paid = Assert.Single(prices, p => p.Model == "vendor/model");
        Assert.Equal("OpenRouter", paid.Provider);
        Assert.Equal("USD", paid.Currency);
        Assert.Equal(1.25m, paid.InputPricePerMillionTokens);
        Assert.Equal(10m, paid.OutputPricePerMillionTokens);
        var free = Assert.Single(prices, p => p.Model == "vendor/free");
        Assert.Equal(0m, free.InputPricePerMillionTokens);
        Assert.Equal(0m, free.OutputPricePerMillionTokens);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"data\":null}")]
    [InlineData("{\"data\":{}}")]
    [InlineData("{\"data\":[{\"id\":\"x\",\"pricing\":{\"prompt\":\"-1\",\"completion\":\"0\"}}]}")]
    [InlineData("{\"data\":[{\"id\":\"x\",\"pricing\":{\"prompt\":\"0\"}}]}")]
    [InlineData("{\"data\":[{\"id\":\"x\",\"pricing\":{\"prompt\":\"1e30\",\"completion\":\"0\"}}]}")]
    [InlineData("{\"data\":[{\"id\":\"x\",\"pricing\":{\"prompt\":\"0\",\"completion\":\"0\"}},{\"id\":\"X\",\"pricing\":{\"prompt\":\"0\",\"completion\":\"0\"}}]}")]
    public async Task Invalid_snapshot_is_not_successful_empty(string json)
    {
        using var http = new HttpClient(new Handler(json));
        await Assert.ThrowsAnyAsync<JsonException>(() => Create(http).GetPricingAsync());
    }

    [Fact]
    public async Task Empty_snapshot_is_distinct_from_invalid_snapshot()
    {
        using var http = new HttpClient(new Handler("""{"data":[]}"""));
        Assert.Empty(await Create(http).GetPricingAsync());
    }

    [Fact]
    public async Task Valid_entries_survive_unusable_entries()
    {
        using var http = new HttpClient(new Handler("""{"data":[null,{"id":"bad"},{"id":"valid","pricing":{"prompt":"0","completion":"0"}}]}"""));
        var price = Assert.Single(await Create(http).GetPricingAsync());
        Assert.Equal("valid", price.Model);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Http_failure_is_not_successful_empty(HttpStatusCode status)
    {
        using var http = new HttpClient(new Handler("{}", status));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Create(http).GetPricingAsync());
        Assert.Equal(status, error.StatusCode);
    }

    [Fact]
    public async Task Precancelled_discovery_does_not_send_request()
    {
        using var handler = new Handler("{}");
        using var http = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(http).GetPricingAsync(cancellation.Token));
        Assert.Null(handler.Method);
    }

    private static OpenRouterModelPricingSource Create(HttpClient http,
        string endpoint = "https://example.invalid/api/v1", string key = "") =>
        new(http, Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
        {
            Endpoint = endpoint, ApiKey = key
        }));

    private sealed class Handler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Uri { get; private set; }
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json)
            });
        }
    }
}
