using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Providers;
using PulseStack.Abstractions.Persistence.AIAssets.Serialization;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Persistence.AIAssets.Mapping;
using PulseStack.Core.Runtime.Realization;
using PulseStack.Providers.OpenRouter.DependencyInjection;
using PulseStack.Providers.OpenRouter.Factories;
using PulseStack.Providers.OpenRouter.Options;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Restored_model_executes_without_named_registration(bool? routing)
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "authoring-key";
            options.AddConfiguredModel("research", model =>
            {
                model.Id = "openai/test-model";
                model.Temperature = 0.3f;
                model.MaxOutputTokens = 1024;
                model.Routing.AllowFallbacks = routing;
            });
        });
        string json;
        using (var authoring = services.BuildServiceProvider())
        {
            var asset = authoring.GetRequiredService<ModelAssetFactory>().CreateNamed(
                AssetId.New(), "research", authoring.GetRequiredService<INamedModelCatalog>());
            json = new AIAssetDocumentCodec().SerializeToString(new AIAssetDocumentMapper().ToDocument(asset));
        }

        var restored = Assert.IsType<ModelAsset>(new AIAssetDocumentMapper().FromDocument(
            new AIAssetDocumentCodec().Deserialize(json)));
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var factory = new OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
            {
                ApiKey = "execution-key",
                Endpoint = "https://offline.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        using var client = new ModelRealizer(new OfflineResolver(factory)).Realize(restored);
        var options = new ChatOptions
        {
            Temperature = restored.Options.Settings.Temperature,
            MaxOutputTokens = restored.Options.Settings.MaxOutputTokens
        };
        var messages = new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") };
        var response = await client.GetResponseAsync(messages, options);
        Assert.Equal("answer", response.Text);
        Assert.Equal(7L, response.Usage!.TotalTokenCount);
        var answer = new StringBuilder();
        await foreach (var update in client.GetStreamingResponseAsync(messages, options))
            answer.Append(update.Text);
        Assert.Equal("answer", answer.ToString());
        Assert.Equal(2, handler.Bodies.Count);
        foreach (var body in handler.Bodies)
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            Assert.Equal(0.3f, root.GetProperty("temperature").GetSingle());
            Assert.True(root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit));
            Assert.Equal(1024, limit.GetInt32());
            if (routing.HasValue)
                Assert.Equal(routing.Value, root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            else
                Assert.False(root.TryGetProperty("provider", out _));
        }
    }

    [Fact]
    public async Task Concurrent_configured_and_legacy_clients_do_not_share_routing()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var factory = new OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
            {
                ApiKey = "offline-test-key",
                Endpoint = "https://offline.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        using var enabled = factory.Create("openai/enabled",
            new ProviderModelConfiguration("OpenRouter", 1, """{"allowFallbacks":true}"""));
        using var disabled = factory.Create("openai/disabled",
            new ProviderModelConfiguration("OpenRouter", 1, """{"allowFallbacks":false}"""));
        using var legacy = factory.Create("openai/legacy");
        var options = new ChatOptions { Temperature = 0.3f, MaxOutputTokens = 1024 };
        var messages = new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") };
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(i =>
            Task.Run(() => ((i % 3) switch { 0 => enabled, 1 => disabled, _ => legacy })
                .GetResponseAsync(messages, options))));
        Assert.All(responses, response =>
        {
            Assert.Equal("answer", response.Text);
            Assert.Equal(7L, response.Usage!.TotalTokenCount);
        });
        Assert.Null(options.RawRepresentationFactory);
        Assert.Equal(12, handler.Bodies.Count);
        foreach (var body in handler.Bodies)
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            switch (root.GetProperty("model").GetString())
            {
                case "openai/enabled":
                    Assert.True(root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
                    break;
                case "openai/disabled":
                    Assert.False(root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
                    break;
                case "openai/legacy":
                    Assert.False(root.TryGetProperty("provider", out _));
                    break;
                default:
                    throw new InvalidOperationException("Unexpected request model.");
            }
        }
    }

    [Fact]
    public async Task Configured_client_rejects_caller_owned_native_options_before_transport()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var factory = new OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
            {
                ApiKey = "offline-test-key",
                Endpoint = "https://offline.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        using var client = factory.Create("openai/test-model",
            new ProviderModelConfiguration("OpenRouter", 1, """{"allowFallbacks":false}"""));
        var native = new ChatCompletionOptions();
        var options = new ChatOptions { RawRepresentationFactory = _ => native };
        var messages = new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") };
        await Assert.ThrowsAsync<NotSupportedException>(async () =>
            await client.GetResponseAsync(messages, options));
        await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(messages, options))
                _ = update;
        });
        Assert.Empty(handler.Bodies);
        Assert.NotNull(options.RawRepresentationFactory);
    }

    [Fact]
    public async Task Execute_restored_restart_probe()
    {
        var phase = Environment.GetEnvironmentVariable("PULSESTACK_ROUTING_RESTART_PHASE");
        if (phase != "restore")
            return;
        var path = Environment.GetEnvironmentVariable("PULSESTACK_ROUTING_RESTART_PATH");
        Assert.False(string.IsNullOrEmpty(path));
        Assert.NotEqual(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            File.ReadAllText(path! + ".pid"));
        var json = File.ReadAllText(path!);
        var restored = Assert.IsType<ModelAsset>(new AIAssetDocumentMapper().FromDocument(
            new AIAssetDocumentCodec().Deserialize(json)));
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var factory = new OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new OpenRouterOptions
            {
                ApiKey = "execution-key",
                Endpoint = "https://offline.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        using var client = new ModelRealizer(new OfflineResolver(factory)).Realize(restored);
        var messages = new[] { new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "test") };
        var response = await client.GetResponseAsync(messages);
        Assert.Equal("answer", response.Text);
        Assert.Equal(7L, response.Usage!.TotalTokenCount);
        var answer = new StringBuilder();
        await foreach (var update in client.GetStreamingResponseAsync(messages))
            answer.Append(update.Text);
        Assert.Equal("answer", answer.ToString());
        Assert.Equal(2, handler.Bodies.Count);
        foreach (var body in handler.Bodies)
        {
            using var document = JsonDocument.Parse(body);
            Assert.Equal("openai/test-model", document.RootElement.GetProperty("model").GetString());
            Assert.False(document.RootElement.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
        }
        Assert.Equal(json, File.ReadAllText(path!));
    }

    private sealed class OfflineResolver(IChatClientFactory factory) : IProviderResolver
    {
        public IChatClientFactory Resolve(string provider)
        {
            Assert.Equal("OpenRouter", provider);
            return factory;
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            lock (Bodies) Bodies.Add(body);
            using var document = JsonDocument.Parse(body);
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
