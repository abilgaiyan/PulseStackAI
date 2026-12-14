using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Xunit;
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

    private sealed class CompletionHandler : HttpMessageHandler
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
                        "total_tokens": 7,
                        "cost": 0.0025
                      }
                    }
                    """, Encoding.UTF8, "application/json")
            });
        }
    }
}
