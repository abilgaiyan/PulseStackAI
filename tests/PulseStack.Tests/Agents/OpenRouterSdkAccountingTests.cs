using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Abstractions.Agents;
using PulseStack.Core.Security;
using PulseStack.Core.Tools;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Providers.OpenRouter.Models;
using Xunit.Abstractions;

namespace PulseStack.Tests.Agents;

public sealed class OpenRouterSdkAccountingTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Adapter_preserves_standard_usage_and_exposes_raw_response()
    {
        using var http = new HttpClient(new CompletionHandler());
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();

        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, "test")]);

        Assert.Equal("answer", response.Text);
        Assert.NotNull(response.Usage);
        Assert.Equal(5L, response.Usage.InputTokenCount);
        Assert.Equal(2L, response.Usage.OutputTokenCount);
        Assert.Equal(7L, response.Usage.TotalTokenCount);

        output.WriteLine("Response raw representation: " +
            (response.RawRepresentation?.GetType().FullName ?? "absent"));
        if (response.RawRepresentation is ChatCompletion completion)
        {
            output.WriteLine("SDK wire representation: " +
                ModelReaderWriter.Write(completion, ModelReaderWriterOptions.Json).ToString());
        }
    }

    [Theory]
    [InlineData("0.0025", "OpenRouter", "0.0025")]
    [InlineData("0", "openrouter", "0")]
    [InlineData("-1", "OpenRouter", null)]
    [InlineData("null", "OpenRouter", null)]
    [InlineData("\"invalid\"", "OpenRouter", null)]
    [InlineData(null, "OpenRouter", null)]
    [InlineData("0.0025", "OpenAI", null)]
    public async Task Extractor_preserves_only_valid_openrouter_cost(
        string? wireCost, string provider, string? expected)
    {
        using var http = new HttpClient(new CompletionHandler(wireCost));
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, "test")]);

        response.Usage = null;
        var cost = new OpenRouterReportedCostExtractor().Extract(response,
            new UsageExtractionContext { Provider = provider });

        if (expected is null)
        {
            Assert.Null(cost);
            return;
        }

        Assert.NotNull(cost);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    [Fact]
    public async Task Registered_extractor_accounts_for_actual_sdk_response()
    {
        var services = new ServiceCollection();
        services.UseOpenRouter("offline-test-key", "openai/test-model");
        services.UseOpenRouter("offline-test-key", "openai/test-model");
        using var provider = services.BuildServiceProvider();
        var extractors = provider.GetServices<IReportedCostExtractor>().ToArray();
        Assert.IsType<OpenRouterReportedCostExtractor>(Assert.Single(extractors));

        using var http = new HttpClient(new CompletionHandler());
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, null,
            null, "openai/test-model", null, new RuntimeEventDispatcher(),
            provider: "OpenRouter", reportedCostExtractors: extractors);
        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "test", CurrentOutput = "test"
        });

        Assert.Equal("answer", result.Text);
        Assert.Equal(7L, Assert.IsType<AIUsage>(result.Usage).TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(0.0025m, cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    private sealed class CompletionHandler(string? wireCost = "0.0025") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "id": "offline-completion",
                      "object": "chat.completion",
                      "created": 1700000000,
                      "model": "openai/test-model",
                      "choices": [{
                        "index": 0,
                        "message": {"role": "assistant", "content": "answer"},
                        "finish_reason": "stop"
                      }],
                      "usage": {
                        "prompt_tokens": 5,
                        "completion_tokens": 2,
                        "total_tokens": 7
                        COST_FIELD
                      }
                    }
                    """.Replace("COST_FIELD", wireCost is null ? string.Empty : ", \"cost\": " + wireCost,
                    StringComparison.Ordinal), Encoding.UTF8, "application/json")
            });
        }
    }
}
