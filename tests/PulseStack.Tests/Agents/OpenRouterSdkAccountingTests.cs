using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Xunit;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Providers;
using PulseStack.Abstractions.Runtime.Realization.Composition;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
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
using PulseStack.Abstractions.Runtime.Costing;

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

    [Fact]
    public async Task Composed_agent_receives_registered_extractor_automatically()
    {
        using var http = new HttpClient(new CompletionHandler());
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var model = new ModelAssetFactory(new OfflineModelCatalog()).Create(
            new ModelAssetOptions("OpenRouter", "openai/test-model"));
        var services = new ServiceCollection();
        services.AddSingleton<IProviderResolver>(new OfflineProviderResolver(client));
        services.AddSingleton<IAsset>(model);
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.UseOpenRouter("offline-test-key", "openai/test-model");

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var composer = scope.ServiceProvider.GetRequiredService<IAgentComposer>();
        var definition = new AgentDefinitionFactory().Create(new AgentDefinitionOptions
        {
            Name = "AccountingAgent",
            Goal = "Verify provider accounting",
            Role = "Test worker",
            Model = new AssetReference(model.Type, model.Id, model.Urn, model.Version)
        });
        var agent = await composer.ComposeAsync(definition);
        var result = await agent.RunAsync("test");

        Assert.Equal("answer", result.Text);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal("OpenRouter", usage.Provider);
        Assert.Equal(7L, usage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(0.0025m, cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0f, 1024)]
    [InlineData(0.3f, 4096)]
    public async Task Named_model_document_roundtrip_executes_without_alias_registration(float? temperature, int? tokens)
    {
        using var handler = new CompletionHandler();
        using var http = new HttpClient(handler);
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(http)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var authoring = new ServiceCollection();
        authoring.AddPulseStack();
        authoring.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-test-key";
            options.AddModel("research", model =>
            {
                model.Id = "openai/test-model";
                model.Temperature = temperature;
                model.MaxOutputTokens = tokens;
            });
        });
        using var authoringProvider = authoring.BuildServiceProvider();
        var authored = authoringProvider.GetRequiredService<ModelAssetFactory>().CreateNamed(
            AssetId.New(), "research", authoringProvider.GetRequiredService<INamedModelCatalog>());
        var mapper = new PulseStack.Core.Persistence.AIAssets.Mapping.AIAssetDocumentMapper();
        var codec = new PulseStack.Abstractions.Persistence.AIAssets.Serialization.AIAssetDocumentCodec();
        var model = Assert.IsType<ModelAsset>(mapper.FromDocument(codec.Deserialize(codec.Serialize(mapper.ToDocument(authored)))));
        Assert.Equal(authored.Id, model.Id);
        Assert.Equal(authored.Urn, model.Urn);
        Assert.Equal(authored.Version, model.Version);
        Assert.Equal(authored.Options, model.Options);
        var services = new ServiceCollection();
        services.AddSingleton<IProviderResolver>(new OfflineProviderResolver(client));
        services.AddSingleton<IAsset>(model);
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.UseOpenRouter("offline-test-key", "openai/test-model");

        await using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetRequiredService<INamedModelCatalog>().GetModels());
        await using var scope = provider.CreateAsyncScope();
        var composer = scope.ServiceProvider.GetRequiredService<IAgentComposer>();
        var definition = new AgentDefinitionFactory().Create(new AgentDefinitionOptions
        {
            Name = "AccountingAgent",
            Goal = "Verify provider accounting",
            Role = "Test worker",
            Model = new AssetReference(model.Type, model.Id, model.Urn, model.Version)
        });
        var agent = await composer.ComposeAsync(definition);
        var result = await agent.RunAsync("test");

        using var request = System.Text.Json.JsonDocument.Parse(Assert.IsType<string>(handler.RequestBody));
        var root = request.RootElement;
        if (temperature.HasValue)
            Assert.Equal(temperature.Value, root.GetProperty("temperature").GetSingle());
        else
            Assert.False(root.TryGetProperty("temperature", out _));
        if (tokens.HasValue)
        {
            var hasLimit = root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit);
            Assert.True(hasLimit);
            Assert.Equal(tokens.Value, limit.GetInt32());
        }
        else
        {
            Assert.False(root.TryGetProperty("max_completion_tokens", out _));
            Assert.False(root.TryGetProperty("max_tokens", out _));
        }

        Assert.Equal("answer", result.Text);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal("OpenRouter", usage.Provider);
        Assert.Equal(7L, usage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(0.0025m, cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Configured_model_roundtrip_preserves_agent_accounting(bool? routing)
    {
        using var handler = new CompletionHandler();
        using var http = new HttpClient(handler);
        var factory = new PulseStack.Providers.OpenRouter.Factories.OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new PulseStack.Providers.OpenRouter.Options.OpenRouterOptions
            {
                ApiKey = "offline-test-key",
                Endpoint = "https://openrouter.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        float? temperature = 0.3f;
        int? tokens = 4096;
        var authoring = new ServiceCollection();
        authoring.AddPulseStack();
        authoring.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-test-key";
            options.AddConfiguredModel("research", model =>
            {
                model.Id = "openai/test-model";
                model.Temperature = temperature;
                model.MaxOutputTokens = tokens;
                model.Routing.AllowFallbacks = routing;
            });
        });
        using var authoringProvider = authoring.BuildServiceProvider();
        var authored = authoringProvider.GetRequiredService<ModelAssetFactory>().CreateNamed(
            AssetId.New(), "research", authoringProvider.GetRequiredService<INamedModelCatalog>());
        var mapper = new PulseStack.Core.Persistence.AIAssets.Mapping.AIAssetDocumentMapper();
        var codec = new PulseStack.Abstractions.Persistence.AIAssets.Serialization.AIAssetDocumentCodec();
        var model = Assert.IsType<ModelAsset>(mapper.FromDocument(codec.Deserialize(codec.Serialize(mapper.ToDocument(authored)))));
        Assert.Equal(authored.Id, model.Id);
        Assert.Equal(authored.Urn, model.Urn);
        Assert.Equal(authored.Version, model.Version);
        Assert.Equal(authored.Options, model.Options);
        var services = new ServiceCollection();
        services.AddSingleton<IProviderResolver>(new ConfiguredProviderResolver(factory));
        services.AddSingleton<IAsset>(model);
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.UseOpenRouter("offline-test-key", "openai/test-model");

        await using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetRequiredService<INamedModelCatalog>().GetModels());
        await using var scope = provider.CreateAsyncScope();
        var composer = scope.ServiceProvider.GetRequiredService<IAgentComposer>();
        var definition = new AgentDefinitionFactory().Create(new AgentDefinitionOptions
        {
            Name = "AccountingAgent",
            Goal = "Verify provider accounting",
            Role = "Test worker",
            Model = new AssetReference(model.Type, model.Id, model.Urn, model.Version)
        });
        var agent = await composer.ComposeAsync(definition);
        var result = await agent.RunAsync("test");

        using var request = System.Text.Json.JsonDocument.Parse(Assert.IsType<string>(handler.RequestBody));
        var root = request.RootElement;
        if (routing.HasValue)
            Assert.Equal(routing.Value, root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
        else
            Assert.False(root.TryGetProperty("provider", out _));
        if (temperature.HasValue)
            Assert.Equal(temperature.Value, root.GetProperty("temperature").GetSingle());
        else
            Assert.False(root.TryGetProperty("temperature", out _));
        if (tokens.HasValue)
        {
            var hasLimit = root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit);
            Assert.True(hasLimit);
            Assert.Equal(tokens.Value, limit.GetInt32());
        }
        else
        {
            Assert.False(root.TryGetProperty("max_completion_tokens", out _));
            Assert.False(root.TryGetProperty("max_tokens", out _));
        }

        Assert.Equal("answer", result.Text);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal("OpenRouter", usage.Provider);
        Assert.Equal(7L, usage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(0.0025m, cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    [Theory]
    [InlineData(ModelPricingMode.Automatic, null, "0.000009")]
    [InlineData(ModelPricingMode.Configured, null, "0.000014")]
    [InlineData(ModelPricingMode.Disabled, null, null)]
    [InlineData(ModelPricingMode.Automatic, "0.0025", "0.0025")]
    [InlineData(ModelPricingMode.Configured, "0.0025", "0.0025")]
    [InlineData(ModelPricingMode.Disabled, "0", "0")]
    public async Task Composed_agent_honors_pricing_configuration(
        ModelPricingMode mode, string? wireCost, string? expected)
    {
        using var handler = new PricingHandler();
        using var pricingHttp = new HttpClient(handler);
        using var completionHttp = new HttpClient(new CompletionHandler(wireCost));
        var sdk = new OpenAIClient(new ApiKeyCredential("offline-test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://openrouter.invalid/api/v1"),
                Transport = new HttpClientPipelineTransport(completionHttp)
            });
        using var client = sdk.GetChatClient("openai/test-model").AsIChatClient();
        var model = new ModelAssetFactory(new OfflineModelCatalog()).Create(
            new ModelAssetOptions("OpenRouter", "openai/test-model"));
        var services = new ServiceCollection();
        services.AddSingleton(pricingHttp);
        services.AddSingleton<IProviderResolver>(new OfflineProviderResolver(client));
        services.AddSingleton<IAsset>(model);
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.UseOpenRouter(options =>
        {
            options.ApiKey = "offline-test-key";
            options.Model = "openai/test-model";
            options.Endpoint = "https://openrouter.invalid/api/v1";
            if (mode == ModelPricingMode.Configured)
                options.Pricing.UseConfigured(2m, 2m);
            else if (mode == ModelPricingMode.Disabled)
                options.Pricing.Disable();
        });

        await using var provider = services.BuildServiceProvider();
        await provider.RefreshModelPricingAsync();
        var expectedCalls = mode == ModelPricingMode.Automatic ? 1 : 0;
        Assert.Equal(expectedCalls, handler.Calls);
        await using var scope = provider.CreateAsyncScope();
        var composer = scope.ServiceProvider.GetRequiredService<IAgentComposer>();
        var definition = new AgentDefinitionFactory().Create(new AgentDefinitionOptions
        {
            Name = "AccountingAgent",
            Goal = "Verify provider accounting",
            Role = "Test worker",
            Model = new AssetReference(model.Type, model.Id, model.Urn, model.Version)
        });
        var agent = await composer.ComposeAsync(definition);
        var result = await agent.RunAsync("test");

        Assert.Equal("answer", result.Text);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal("OpenRouter", usage.Provider);
        Assert.Equal(7L, usage.TotalTokens);
        Assert.Equal(expectedCalls, handler.Calls);
        if (expected is null)
        {
            Assert.Null(result.Cost);
            return;
        }

        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            cost.TotalCost);
        Assert.Equal(wireCost is null ? AICostSource.Estimated : AICostSource.ProviderReported,
            cost.Source);
        Assert.Equal("USD", cost.Currency);
        Assert.False(cost.IsPartial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Configured_runtime_preserves_routing_and_accounting_across_tool_iterations(bool routing)
    {
        using var handler = new ToolLoopHandler();
        using var http = new HttpClient(handler);
        var factory = new PulseStack.Providers.OpenRouter.Factories.OpenRouterChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(new PulseStack.Providers.OpenRouter.Options.OpenRouterOptions
            {
                ApiKey = "offline-test-key",
                Endpoint = "https://openrouter.invalid/api/v1"
            }), new HttpClientPipelineTransport(http));
        using var client = factory.Create("openai/test-model",
            new ProviderModelConfiguration("OpenRouter", 1,
                routing ? """{"allowFallbacks":true}""" : """{"allowFallbacks":false}"""));
        var registry = new ToolRegistry();
        registry.Register(new PulseStack.Tools.BuiltIn.CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, 0.3f, registry,
            null, "openai/test-model", null, new RuntimeEventDispatcher(),
            provider: "OpenRouter", reportedCostExtractors: [new OpenRouterReportedCostExtractor()],
            maxOutputTokens: 4096);
        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "Calculate 5 * 5", CurrentOutput = "Calculate 5 * 5"
        });
        Assert.Equal("The result is 25.", result.Text);
        Assert.Equal(14L, Assert.IsType<AIUsage>(result.Usage).TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(0.005m, cost.TotalCost);
        Assert.Equal(AICostSource.ProviderReported, cost.Source);
        Assert.False(cost.IsPartial);
        Assert.Equal(2, handler.Bodies.Count);
        foreach (var body in handler.Bodies)
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            var root = document.RootElement;
            Assert.Equal(routing, root.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            Assert.Equal(0.3f, root.GetProperty("temperature").GetSingle());
            Assert.True(root.TryGetProperty("max_completion_tokens", out var limit)
                || root.TryGetProperty("max_tokens", out limit));
            Assert.Equal(4096, limit.GetInt32());
        }
    }

    private sealed class ToolLoopHandler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var answer = Bodies.Count == 1
                ? """{"tool":"calculator","input":"5 * 5"}"""
                : "The result is 25.";
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                id = "offline-tool-" + Bodies.Count,
                @object = "chat.completion",
                created = 1700000000,
                model = "openai/test-model",
                choices = new[] { new { index = 0, message = new { role = "assistant", content = answer }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 5, completion_tokens = 2, total_tokens = 7, cost = 0.0025m }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class PricingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"openai/test-model","pricing":{"prompt":"0.000001","completion":"0.000002"}}]}""",
                    Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class OfflineModelCatalog : IModelCatalog
    {
        public IReadOnlyCollection<ProviderModelDescriptor> GetModels() =>
            [new ProviderModelDescriptor("OpenRouter", "openai/test-model")];

        public bool Contains(string provider, string model) =>
            provider == "OpenRouter" && model == "openai/test-model";
    }

    private sealed class ConfiguredProviderResolver(IChatClientFactory factory) : IProviderResolver
    {
        public IChatClientFactory Resolve(string provider)
        {
            Assert.Equal("OpenRouter", provider);
            return factory;
        }
    }

    private sealed class OfflineProviderResolver(IChatClient client) : IProviderResolver
    {
        public IChatClientFactory Resolve(string provider)
        {
            Assert.Equal("OpenRouter", provider);
            return new OfflineClientFactory(client);
        }
    }

    private sealed class OfflineClientFactory(IChatClient client) : IChatClientFactory
    {
        public IChatClient Create(string model)
        {
            Assert.Equal("openai/test-model", model);
            return client;
        }
    }

    private sealed class CompletionHandler(string? wireCost = "0.0025") : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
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
            };
        }
    }
}
