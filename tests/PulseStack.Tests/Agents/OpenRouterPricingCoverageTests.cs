using System.Net;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Providers.OpenRouter.Models;
using PulseStack.Providers.OpenRouter.Options;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class OpenRouterPricingCoverageTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData(",\"request\":\"0\"", false)]
    [InlineData(",\"request\":\"0.01\"", true)]
    [InlineData(",\"image\":\"0.02\"", true)]
    [InlineData(",\"input_cache_read\":\"0.0000001\"", true)]
    [InlineData(",\"future_dimension\":null", true)]
    [InlineData(",\"future_dimension\":\"invalid\"", true)]
    public async Task Additional_rates_determine_estimate_coverage(string additional, bool partial)
    {
        using var http = new HttpClient(new PricingHandler(additional));
        var source = new OpenRouterModelPricingSource(http,
            Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions()));
        var pricing = Assert.Single(await source.GetPricingAsync());
        Assert.Equal(partial, pricing.IsPartial);
        Assert.Equal(1m, pricing.InputPricePerMillionTokens);
        Assert.Equal(2m, pricing.OutputPricePerMillionTokens);

        var cost = new CostCalculator().Calculate(new AIUsage
        {
            PromptTokens = 5, CompletionTokens = 2
        }, pricing);
        Assert.Equal(0.000009m, cost.TotalCost);
        Assert.Equal(partial, cost.IsPartial);
        Assert.Equal(AICostSource.Estimated, cost.Source);
    }

    private sealed class PricingHandler(string additional) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = "{\"data\":[{\"id\":\"example/model\",\"pricing\":{\"prompt\":\"0.000001\",\"completion\":\"0.000002\"" +
                additional + "}}]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json)
            });
        }
    }
}
