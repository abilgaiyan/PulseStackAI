using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class OpenRouterRoutingSdkTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native_options_preserve_routing_and_common_settings(bool? allowFallbacks)
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://offline.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var options = new ChatOptions
        {
            Temperature = 0.3f,
            MaxOutputTokens = 1024,
            RawRepresentationFactory = _ =>
            {
                var native = new ChatCompletionOptions();
#pragma warning disable SCME0001
                if (allowFallbacks.HasValue)
                    native.Patch.Set("$.provider.allow_fallbacks"u8, allowFallbacks.Value);
#pragma warning restore SCME0001
                return native;
            }
        };

        for (var i = 0; i < 2; i++)
        {
            var response = await client.GetResponseAsync(
                new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") },
                options);
            Assert.Equal("answer", response.Text);
        }

        Assert.Equal(2, handler.Bodies.Count);
        Assert.All(handler.Bodies, body =>
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            Assert.Equal(0.3f, root.GetProperty("temperature").GetSingle());
            Assert.True(root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit));
            Assert.Equal(1024, limit.GetInt32());
            if (allowFallbacks.HasValue)
                Assert.Equal(allowFallbacks.Value,
                    root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            else
                Assert.False(root.TryGetProperty("provider", out _));
        });
    }

    [Fact]
    public async Task Streaming_requests_preserve_independent_routing_options()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://offline.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();

        foreach (var allowFallbacks in new bool?[] { false, true, null, false })
        {
            var options = new ChatOptions
            {
                Temperature = 0.3f,
                MaxOutputTokens = 1024,
                RawRepresentationFactory = _ =>
                {
                    var native = new ChatCompletionOptions();
#pragma warning disable SCME0001
                    if (allowFallbacks.HasValue)
                        native.Patch.Set("$.provider.allow_fallbacks"u8, allowFallbacks.Value);
#pragma warning restore SCME0001
                    return native;
                }
            };
            var answer = new StringBuilder();
            await foreach (var update in client.GetStreamingResponseAsync(
                new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") }, options))
                answer.Append(update.Text);
            Assert.Equal("answer", answer.ToString());

            using var document = JsonDocument.Parse(handler.Bodies[^1]);
            var root = document.RootElement;
            Assert.True(root.GetProperty("stream").GetBoolean());
            Assert.Equal(0.3f, root.GetProperty("temperature").GetSingle());
            Assert.True(root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit));
            Assert.Equal(1024, limit.GetInt32());
            if (allowFallbacks.HasValue)
                Assert.Equal(allowFallbacks.Value,
                    root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            else
                Assert.False(root.TryGetProperty("provider", out _));
        }
        Assert.Equal(4, handler.Bodies.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Production_factory_applies_configuration_to_requests(bool routing)
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var factory = new PulseStack.Providers.OpenRouter.Factories.OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new PulseStack.Providers.OpenRouter.Options.OpenRouterOptions
            {
                ApiKey = "offline-test-key",
                Endpoint = "https://offline.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        var configuration = new PulseStack.Abstractions.Models.ProviderModelConfiguration(
            "OpenRouter", 1, routing ? """{"allowFallbacks":true}""" : """{"allowFallbacks":false}""");
        using var client = factory.Create("openai/test-model", configuration);
        using var legacy = factory.Create("openai/test-model");
        var options = new ChatOptions { Temperature = 0.3f, MaxOutputTokens = 1024 };
        var messages = new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") };
        Assert.Equal("answer", (await client.GetResponseAsync(messages, options)).Text);
        var answer = new StringBuilder();
        await foreach (var update in client.GetStreamingResponseAsync(messages, options))
            answer.Append(update.Text);
        Assert.Equal("answer", answer.ToString());
        Assert.Equal("answer", (await legacy.GetResponseAsync(messages, options)).Text);
        Assert.Null(options.RawRepresentationFactory);
        Assert.Equal(3, handler.Bodies.Count);
        for (var i = 0; i < 3; i++)
        {
            using var document = JsonDocument.Parse(handler.Bodies[i]);
            var root = document.RootElement;
            Assert.Equal(0.3f, root.GetProperty("temperature").GetSingle());
            if (i < 2)
                Assert.Equal(routing, root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            else
                Assert.False(root.TryGetProperty("provider", out _));
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            using var document = JsonDocument.Parse(Bodies[^1]);
            if (document.RootElement.TryGetProperty("stream", out var stream) && stream.GetBoolean())
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """
                        data: {"id":"offline-stream","object":"chat.completion.chunk","created":1700000000,"model":"openai/test-model","choices":[{"index":0,"delta":{"role":"assistant","content":"answer"},"finish_reason":null}]}

                        data: {"id":"offline-stream","object":"chat.completion.chunk","created":1700000000,"model":"openai/test-model","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

                        data: [DONE]
                        """ + "\n\n", Encoding.UTF8, "text/event-stream")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "id":"offline-completion",
                      "object":"chat.completion",
                      "created":1700000000,
                      "model":"openai/test-model",
                      "choices":[{"index":0,"message":{"role":"assistant","content":"answer"},"finish_reason":"stop"}],
                      "usage":{"prompt_tokens":5,"completion_tokens":2,"total_tokens":7}
                    }
                    """, Encoding.UTF8, "application/json")
            };
        }
    }
}
