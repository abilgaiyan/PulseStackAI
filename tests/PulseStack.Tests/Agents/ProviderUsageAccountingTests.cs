using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Agents.Runtime.Diagnostics.Events;
using PulseStack.Core.Security;
using PulseStack.Core.Tools;
using PulseStack.Tools.BuiltIn;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ProviderUsageAccountingTests
{
    [Fact]
    public void Explicit_zero_is_not_missing_usage()
    {
        var extractor = new ChatResponseUsageExtractor();
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "answer"));
        Assert.Null(extractor.Extract(response, new UsageExtractionContext()));
        response.Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0 };
        var usage = Assert.IsType<AIUsage>(extractor.Extract(response, new UsageExtractionContext()));
        Assert.Equal(0L, usage.TotalTokens);
        Assert.False(usage.IsPartial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tool_loop_aggregates_reported_responses(bool missingIntermediateUsage)
    {
        using var client = new Client(missingIntermediateUsage);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator()));
        var result = await runtime.RunAsync(new PipelineContext { Input = "calculate", CurrentOutput = "calculate" });
        Assert.Equal("25", result.Text);
        Assert.Equal(2, client.Calls);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(missingIntermediateUsage ? 7L : 14L, usage.TotalTokens);
        Assert.Equal(missingIntermediateUsage, usage.IsPartial);
        AssertCost(result.Cost, missingIntermediateUsage ? 7L : 14L, missingIntermediateUsage);
    }

    [Fact]
    public async Task Tool_loop_fallback_includes_all_four_responses()
    {
        using var client = new Client(false, 3);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator()));
        var result = await runtime.RunAsync(new PipelineContext { Input = "calculate", CurrentOutput = "calculate" });
        Assert.Equal("25", result.Text);
        Assert.Equal(4, client.Calls);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(28L, usage.TotalTokens);
        Assert.False(usage.IsPartial);
        AssertCost(result.Cost, 28L, false);
    }

    [Theory]
    [InlineData(0, false, 7L)]
    [InlineData(1, true, 14L)]
    public async Task Failed_attempt_preserves_reported_usage(int retries, bool success, long tokens)
    {
        var failure = new InvalidOperationException("provider failed");
        using var client = new Client(false, failure: failure);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator()));
        var agent = new RuntimeAgent(runtime);
        var context = new PipelineContext { Input = "calculate", CurrentOutput = "calculate" };
        var execution = new AgentExecutionContext(context, [], CancellationToken.None, agent);
        var result = await runtime.ExecuteAsync(agent, context, execution,
            new PipelineExecutionPolicy { MaxRetries = retries });
        Assert.Equal(success, result.Success);
        Assert.Equal(retries, result.RetryCount);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(tokens, usage.TotalTokens);
        Assert.True(usage.IsPartial);
        AssertCost(result.Cost, tokens, true);
        if (!success)
            Assert.Same(failure, result.Exception);
        Assert.Equal(2 + retries, client.Calls);
    }

    [Theory]
    [InlineData(0L, 0L, 100L, true, false)]
    [InlineData(0L, 0L, 100L, false, false)]
    [InlineData(0L, 0L, 0L, true, false)]
    [InlineData(0L, 0L, null, true, false)]
    [InlineData(0L, 0L, 0L, false, true)]
    [InlineData(5L, 0L, 100L, true, true)]
    public void Estimation_requires_usable_token_breakdown(
        long prompt, long completion, long? total, bool partial, bool expected)
    {
        var resolver = new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator());
        var usage = new AIUsage
        {
            Provider = "openai", Model = "openai/test-model",
            PromptTokens = prompt, CompletionTokens = completion,
            ReportedTotalTokens = total, IsPartial = partial
        };
        var cost = resolver.Resolve(usage);
        if (expected)
        {
            Assert.NotNull(cost);
            Assert.Equal(prompt / 1_000_000m, cost.TotalCost);
            Assert.Equal(partial, cost.IsPartial);
        }
        else
        {
            Assert.Null(cost);
        }

        var reported = new AICost
        {
            Source = AICostSource.ProviderReported, ReportedTotalCost = 0m
        };
        Assert.Same(reported, resolver.Resolve(usage, reported));
    }

    [Fact]
    public void Total_only_usage_survives_aggregation()
    {
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "answer"))
        {
            Usage = new UsageDetails { TotalTokenCount = 100 }
        };
        var usage = Assert.IsType<AIUsage>(new ChatResponseUsageExtractor()
            .Extract(response, new UsageExtractionContext()));
        Assert.Equal(100L, usage.TotalTokens);
        Assert.Equal(0L, usage.PromptTokens);
        Assert.Equal(0L, usage.CompletionTokens);
        Assert.True(usage.IsPartial);
        var aggregate = new PulseStack.Agents.Runtime.Usage.UsageAggregator()
            .Aggregate([usage, new AIUsage { PromptTokens = 5, CompletionTokens = 2 }, null]);
        Assert.Equal(107L, aggregate.TotalTokens);
        Assert.True(aggregate.IsPartial);
    }

    [Fact]
    public async Task Cancelled_execution_propagates_cancellation()
    {
        using var client = new Client(false);
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, new ToolRegistry());
        var agent = new RuntimeAgent(runtime);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new PipelineContext { Input = "calculate", CurrentOutput = "calculate" };
        var execution = new AgentExecutionContext(context, [], cancellation.Token, agent);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.ExecuteAsync(
            agent, context, execution, new PipelineExecutionPolicy { MaxRetries = 1 }, cancellation.Token));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public void Attempt_and_branch_usage_collections_are_independent()
    {
        using var client = new Client(false);
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, new ToolRegistry());
        var agent = new RuntimeAgent(runtime);
        var context = new PipelineContext { Input = "calculate", CurrentOutput = "calculate" };
        var execution = new AgentExecutionContext(context, [], CancellationToken.None, agent);
        var first = execution.CreateAttempt(context, agent, CancellationToken.None);
        var second = execution.CreateAttempt(context, agent, CancellationToken.None);
        var branch = execution.CreateBranch();
        first.ReportedUsage.Add(new AIUsage { PromptTokens = 5 });
        first.ReportedCosts.Add(new AICost { PromptCost = 1m });
        Assert.Empty(second.ReportedCosts);
        Assert.Empty(branch.ReportedCosts);
        Assert.Empty(execution.ReportedCosts);
        Assert.Empty(second.ReportedUsage);
        Assert.Empty(branch.ReportedUsage);
        Assert.Empty(execution.ReportedUsage);
    }

    [Theory]
    [InlineData(0, false, 14L)]
    [InlineData(1, true, 21L)]
    public async Task Completion_dispatch_failure_does_not_double_count_usage(
        int retries, bool success, long tokens)
    {
        using var client = new Client(false);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator()));
        var agent = new RuntimeAgent(runtime);
        var failure = new InvalidOperationException("completion dispatch failed");
        var context = new PipelineContext { Input = "calculate", CurrentOutput = "calculate" };
        var execution = new AgentExecutionContext(context, [], CancellationToken.None, agent,
            eventDispatcher: new FailFirstCompletionDispatcher(failure));
        var result = await runtime.ExecuteAsync(agent, context, execution,
            new PipelineExecutionPolicy { MaxRetries = retries });
        Assert.Equal(success, result.Success);
        Assert.Equal(retries, result.RetryCount);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(tokens, usage.TotalTokens);
        Assert.False(usage.IsPartial);
        AssertCost(result.Cost, tokens, false);
        Assert.Equal(2 + retries, client.Calls);
        if (!success)
            Assert.Same(failure, result.Exception);
    }

    [Theory]
    [InlineData("OpenRouter", "OpenRouter", 2)]
    [InlineData(null, "openai", 1)]
    public async Task Configured_provider_controls_tool_loop_pricing(
        string? provider, string expectedProvider, int rate)
    {
        using var client = new Client(false);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var pricing = new RecordingPricingProvider();
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(pricing, new CostCalculator()),
            provider: provider);

        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "calculate", CurrentOutput = "calculate"
        });

        Assert.Equal(2, client.Calls);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(expectedProvider, usage.Provider, ignoreCase: true);
        Assert.Equal("openai/test-model", usage.Model);
        Assert.Equal(14L, usage.TotalTokens);
        Assert.Equal(2, pricing.Lookups.Count);
        Assert.All(pricing.Lookups, lookup =>
        {
            Assert.Equal(expectedProvider, lookup.Provider, ignoreCase: true);
            Assert.Equal("openai/test-model", lookup.Model);
        });
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(14m * rate / 1_000_000m, cost.TotalCost);
        Assert.False(cost.IsPartial);
    }

    private sealed class RecordingPricingProvider : IModelPricingProvider
    {
        public List<(string Provider, string Model)> Lookups { get; } = [];

        public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
        {
            Lookups.Add((provider, model));
            var rate = string.Equals(provider, "OpenRouter", StringComparison.OrdinalIgnoreCase) ? 2m : 1m;
            pricing = new ModelPricing
            {
                Provider = provider, Model = model,
                InputPricePerMillionTokens = rate, OutputPricePerMillionTokens = rate
            };
            return true;
        }
    }

    [Theory]
    [InlineData("reported", "0.005", AICostSource.ProviderReported)]
    [InlineData("zero", "0", AICostSource.ProviderReported)]
    [InlineData("missing", "0.000014", AICostSource.Estimated)]
    [InlineData("throw", "0.000014", AICostSource.Estimated)]
    [InlineData("negative", "0.000014", AICostSource.Estimated)]
    [InlineData("mixed", "0.002507", AICostSource.Mixed)]
    public async Task Reported_cost_precedence_is_applied_per_tool_response(
        string scenario, string expected, AICostSource source)
    {
        using var client = new Client(false);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var extractor = new ScenarioExtractor(scenario);
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools,
            null, null, null, new RuntimeEventDispatcher(),
            costResolver: new ExecutionCostResolver(new TestPricingProvider(), new CostCalculator()),
            provider: "OpenRouter", reportedCostExtractors: [extractor]);

        var result = await runtime.RunAsync(new PipelineContext
        {
            Input = "calculate", CurrentOutput = "calculate"
        });

        Assert.Equal("25", result.Text);
        Assert.Equal(2, client.Calls);
        Assert.Equal(2, extractor.Calls);
        Assert.Equal(14L, Assert.IsType<AIUsage>(result.Usage).TotalTokens);
        var cost = Assert.IsType<AICost>(result.Cost);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), cost.TotalCost);
        Assert.Equal(source, cost.Source);
        Assert.False(cost.IsPartial);
    }

    private sealed class ScenarioExtractor(string scenario) : IReportedCostExtractor
    {
        public int Calls { get; private set; }

        public AICost? Extract(ChatResponse response, UsageExtractionContext context)
        {
            Calls++;
            if (scenario == "throw")
                throw new InvalidOperationException("accounting unavailable");
            if (scenario == "missing" || (scenario == "mixed" && Calls == 2))
                return null;
            return new AICost
            {
                Source = AICostSource.ProviderReported,
                ReportedTotalCost = scenario == "zero" ? 0m : scenario == "negative" ? -1m : 0.0025m,
                Currency = "USD"
            };
        }
    }

    private static void AssertCost(AICost? value, long tokens, bool partial)
    {
        var cost = Assert.IsType<AICost>(value);
        Assert.Equal(tokens / 1000000m, cost.TotalCost);
        Assert.Equal(AICostSource.Estimated, cost.Source);
        Assert.Equal(partial, cost.IsPartial);
    }

    private sealed class TestPricingProvider : IModelPricingProvider
    {
        public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
        {
            pricing = new ModelPricing
            {
                Provider = provider, Model = model,
                InputPricePerMillionTokens = 1m, OutputPricePerMillionTokens = 1m
            };
            return true;
        }
    }

    private sealed class FailFirstCompletionDispatcher(Exception failure) : IRuntimeEventDispatcher
    {
        private bool _failed;

        public void Dispatch(IRuntimeEvent runtimeEvent)
        {
            if (!_failed && runtimeEvent is AgentCompletedEvent { IsSuccess: true })
            {
                _failed = true;
                throw failure;
            }
        }
    }

    private sealed class RuntimeAgent(AgentRuntime runtime) : IAgent, IRuntimeAgentExecutor
    {
        public string Name => "usage-test";
        public Task<AgentResponse> RunAsync(string input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public IAsyncEnumerable<string> StreamAsync(string input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<AgentResponse> RunAsync(PipelineContext context, AgentExecutionContext executionContext,
            CancellationToken cancellationToken = default)
            => runtime.RunCoreAsync(context, executionContext, cancellationToken);
    }

    private sealed class Client(bool missingIntermediateUsage, int toolResponses = 1, Exception? failure = null) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            if (Calls == 2 && failure is not null)
                throw failure;
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant,
                Calls <= toolResponses ? "{\"tool\":\"calculator\",\"input\":\"5 * 5\"}" : "25"));
            response.ModelId = "openai/test-model";
            if (Calls != 1 || !missingIntermediateUsage)
                response.Usage = new UsageDetails { InputTokenCount = 5, OutputTokenCount = 2 };
            return Task.FromResult(response);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
