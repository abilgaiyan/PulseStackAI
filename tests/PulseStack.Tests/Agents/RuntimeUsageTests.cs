using FluentAssertions;
using PulseStack.Agents.Pipelines;
using PulseStack.Agents.Runtime.Observability;
using PulseStack.Abstractions.Agents.Routing;
using PulseStack.Abstractions.Workflows.Conditions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Context;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Agents.Runtime.Costing;
using PulseStack.Agents.Runtime.Usage;
using Xunit;

namespace PulseStack.Tests.Agents;

public class RuntimeUsageTests
{
    [Fact]
    public void UsageAggregator_Should_Combine_Token_Counts()
    {
        var aggregator = new UsageAggregator();

        var usage = aggregator.Aggregate(
        [
            new AIUsage
            {
                Provider = "OpenAI",
                Model = "GPT-5",
                PromptTokens = 1_200,
                CompletionTokens = 300
            },
            new AIUsage
            {
                Provider = "OpenAI",
                Model = "GPT-5",
                PromptTokens = 800,
                CompletionTokens = 200
            },
            null
        ]);

        usage.Provider.Should().Be("OpenAI");
        usage.Model.Should().Be("GPT-5");
        usage.PromptTokens.Should().Be(2_000);
        usage.CompletionTokens.Should().Be(500);
        usage.TotalTokens.Should().Be(2_500);
    }

    [Fact]
    public void UsageAggregator_Should_Mark_Mixed_Providers_And_Models()
    {
        var aggregator = new UsageAggregator();

        var usage = aggregator.Aggregate(
        [
            new AIUsage
            {
                Provider = "OpenAI",
                Model = "GPT-5",
                PromptTokens = 1
            },
            new AIUsage
            {
                Provider = "Groq",
                Model = "llama",
                CompletionTokens = 2
            }
        ]);

        usage.Provider.Should().Be("Multiple");
        usage.Model.Should().Be("Multiple");
        usage.TotalTokens.Should().Be(3);
    }

    [Fact]
    public void UsageExtractorRegistry_Should_Extract_ChatResponse_Usage()
    {
        var registry =
            UsageExtractorRegistry.CreateDefault();

        var response =
            new ChatResponse(
                new ChatMessage(
                    ChatRole.Assistant,
                    "done"))
            {
                ModelId = "test-model",
                Usage = new UsageDetails
                {
                    InputTokenCount = 12,
                    OutputTokenCount = 5
                }
            };

        var usage =
            registry.Extract(
                response,
                new UsageExtractionContext
                {
                    Provider = "TestProvider",
                    Model = "fallback-model"
                });

        usage.Should().NotBeNull();
        usage!.Provider.Should().Be("TestProvider");
        usage.Model.Should().Be("test-model");
        usage.PromptTokens.Should().Be(12);
        usage.CompletionTokens.Should().Be(5);
        usage.TotalTokens.Should().Be(17);
    }

    [Fact]
    public async Task PipelineRuntime_Should_Aggregate_Response_Usage()
    {
        var dispatcher = new RuntimeEventDispatcher();
        var runtime = new PipelineRuntime(dispatcher);
        var agentRuntime = new AgentRuntime(dispatcher);

        var context =
            new PipelineContext
            {
                Input = "input",
                CurrentOutput = "input"
            };

        var result =
            await runtime.ExecuteAsync(
                "UsagePipeline",
                [
                    new UsageAgent(
                        "First",
                        "first",
                        "model-a",
                        10,
                        2),
                    new UsageAgent(
                        "Second",
                        "second",
                        "model-a",
                        4,
                        1)
                ],
                context,
                new SequentialPipelineExecutionStrategy(agentRuntime),
                new PipelineExecutionPolicy(),
                CancellationToken.None);

        result.TotalUsage.Model.Should().Be("model-a");
        result.TotalUsage.PromptTokens.Should().Be(14);
        result.TotalUsage.CompletionTokens.Should().Be(3);
        result.TotalUsage.TotalTokens.Should().Be(17);
    }

    [Fact]
    public void CostCalculator_Should_Calculate_Per_Million_Token_Costs()
    {
        var calculator = new CostCalculator();

        var cost = calculator.Calculate(
            new AIUsage
            {
                Provider = "OpenAI",
                Model = "GPT-5",
                PromptTokens = 1_200,
                CompletionTokens = 300
            },
            new ModelPricing
            {
                Provider = "OpenAI",
                Model = "GPT-5",
                InputPricePerMillionTokens = 1.25m,
                OutputPricePerMillionTokens = 10.00m
            });

        cost.PromptCost.Should().Be(0.0015m);
        cost.CompletionCost.Should().Be(0.003m);
        cost.TotalCost.Should().Be(0.0045m);
        cost.Currency.Should().Be("USD");
    }

    [Theory]
    [InlineData("configured")]
    [InlineData("unconfigured")]
    [InlineData("throwing")]
    [InlineData("pricing-cancelled")]
    [InlineData("mixed")]
    public async Task Pipeline_costing_respects_configuration(string scenario)
    {
        var services = new ServiceCollection();
        services.AddPulseStackAgents();
        if (scenario != "unconfigured")
            services.AddSingleton<IModelPricingCatalog>(new TestPricingCatalog(scenario));

        using var provider = services.BuildServiceProvider();
        var runtime = provider.GetRequiredService<PipelineRuntime>();
        var result = await runtime.ExecuteAsync(
            "CostPipeline",
            [
                new UsageAgent("First", "first", "model-a", 10, 2),
                new UsageAgent("Second", "second", scenario == "mixed" ? "model-b" : "model-a", 4, 1)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            provider.GetRequiredService<SequentialPipelineExecutionStrategy>(),
            cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(17L, result.TotalUsage.TotalTokens);
        if (scenario is "configured" or "mixed")
        {
            Assert.NotNull(result.TotalCost);
            Assert.Equal(scenario == "mixed" ? 0.000044m : 0.000034m, result.TotalCost.TotalCost);
            Assert.False(result.TotalCost.IsPartial);
        }
        else
        {
            Assert.Null(result.TotalCost);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pipeline_success_survives_cost_overflow(bool parallel)
    {
        var dispatcher = new RuntimeEventDispatcher();
        var agentRuntime = new AgentRuntime(dispatcher);
        IPipelineExecutionStrategy strategy = parallel
            ? new ParallelPipelineExecutionStrategy(agentRuntime)
            : new SequentialPipelineExecutionStrategy(agentRuntime);
        var result = await new PipelineRuntime(dispatcher).ExecuteAsync(
            "overflow",
            [
                new UsageAgent("first", "first", "model-a", 1, 1, decimal.MaxValue),
                new UsageAgent("second", "second", "model-a", 1, 1, 1m)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            strategy);

        Assert.True(result.Success);
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Steps.Count);
        Assert.Equal(4L, result.TotalUsage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.True(cost.HasArithmeticOverflow);
        Assert.True(cost.IsPartial);
        Assert.Null(cost.TotalCost);
    }

    [Fact]
    public void Explicit_pricing_provider_is_preserved()
    {
        var services = new ServiceCollection();
        var pricing = new UnconfiguredModelPricingProvider();
        services.AddSingleton<IModelPricingProvider>(pricing);
        services.AddPulseStackAgents();
        using var provider = services.BuildServiceProvider();
        Assert.Same(pricing, provider.GetRequiredService<IModelPricingProvider>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Pipeline_preserves_failed_agent_consumption(bool parallel, bool continueOnFailure)
    {
        var dispatcher = new RuntimeEventDispatcher();
        var agentRuntime = new AccountingRuntime();
        IPipelineExecutionStrategy strategy = parallel
            ? new ParallelPipelineExecutionStrategy(agentRuntime)
            : new SequentialPipelineExecutionStrategy(agentRuntime);
        var result = await new PipelineRuntime(dispatcher).ExecuteAsync(
            "accounting",
            [
                new UsageAgent("first", "first", "model-a", 1, 1),
                new UsageAgent("failed", "failed", "model-a", 1, 1),
                new UsageAgent("last", "last", "model-a", 1, 1)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            strategy,
            new PipelineExecutionPolicy { ContinueOnAgentFailure = continueOnFailure });

        var expectedCount = continueOnFailure ? 3 : 2;
        Assert.False(result.Success);
        Assert.Equal(continueOnFailure ? ExecutionStatus.PartialSuccess : ExecutionStatus.Failed, result.Status);
        Assert.Equal(expectedCount, result.Steps.Count);
        Assert.Single(result.Errors);
        Assert.Equal(expectedCount * 2L, result.TotalUsage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(expectedCount * 0.01m, cost.TotalCost);
        Assert.False(cost.IsPartial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Conditional_pipeline_accounts_only_for_selected_branch(bool condition)
    {
        var pipeline = new ConditionalPipeline("conditional", new FixedCondition(condition), new SilentObserver())
            .AddTrueAgent(new UsageAgent("true", "true", "model-a", 1, 1, 0.01m))
            .AddFalseAgent(new UsageAgent("false", "false", "model-b", 2, 2, 0.02m));
        var result = await pipeline.RunDetailedAsync("input");
        Assert.True(result.Success);
        Assert.Equal(condition ? "true" : "false", Assert.Single(result.Steps).AgentName);
        Assert.Equal(condition ? 2L : 4L, result.TotalUsage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(condition ? 0.01m : 0.02m, cost.TotalCost);
        Assert.False(cost.IsPartial);
    }

    [Fact]
    public async Task Router_pipeline_accounts_only_for_selected_agent()
    {
        var pipeline = new RouterPipeline("router", new LastAgentSelector(), new SilentObserver())
            .Add(new UsageAgent("first", "first", "model-a", 1, 1, 0.01m))
            .Add(new UsageAgent("last", "last", "model-b", 2, 2, 0.02m));
        var result = await pipeline.RunDetailedAsync("input");
        Assert.True(result.Success);
        Assert.Equal("last", Assert.Single(result.Steps).AgentName);
        Assert.Equal(4L, result.TotalUsage.TotalTokens);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(0.02m, cost.TotalCost);
        Assert.False(cost.IsPartial);
    }

    private sealed class FixedCondition(bool value) : ICondition
    {
        public string Name => "fixed";
        public ValueTask<bool> EvaluateAsync(PipelineContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(value);
    }

    private sealed class LastAgentSelector : IAgentSelector
    {
        public ValueTask<IAgent> SelectAsync(PipelineContext context, IReadOnlyCollection<IAgent> agents,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(agents.Last());
    }

    private sealed class SilentObserver : IRuntimeObserver
    {
        public Task OnEventAsync(IRuntimeEvent runtimeEvent, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupted_pipeline_retains_completed_consumption(bool parallel)
    {
        using var cancellation = new CancellationTokenSource();
        var runtime = new InterruptingRuntime(cancellation);
        IPipelineExecutionStrategy strategy = parallel
            ? new ParallelPipelineExecutionStrategy(runtime)
            : new SequentialPipelineExecutionStrategy(runtime);
        var result = await new PipelineRuntime(new RuntimeEventDispatcher()).ExecuteAsync(
            "interrupted",
            [
                new UsageAgent("first", "first", "model-a", 1, 1),
                new UsageAgent("interrupt", "interrupt", "model-a", 1, 1)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            strategy,
            cancellationToken: cancellation.Token);

        Assert.False(result.Success);
        Assert.Equal(ExecutionStatus.Cancelled, result.Status);
        Assert.Equal(2L, result.TotalUsage.TotalTokens);
        Assert.True(result.TotalUsage.IsPartial);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(0.01m, cost.TotalCost);
        Assert.True(cost.IsPartial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unexpected_pipeline_failure_retains_completed_consumption(bool parallel)
    {
        IPipelineExecutionStrategy strategy = parallel
            ? new ParallelPipelineExecutionStrategy(new ThrowingRuntime())
            : new SequentialPipelineExecutionStrategy(new ThrowingRuntime());
        var result = await new PipelineRuntime(new RuntimeEventDispatcher()).ExecuteAsync(
            "interrupted",
            [
                new UsageAgent("first", "first", "model-a", 1, 1),
                new UsageAgent("interrupt", "interrupt", "model-a", 1, 1)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            strategy);

        Assert.False(result.Success);
        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("pipeline_execution_failed", Assert.Single(result.Errors).Code);
        Assert.Equal(2L, result.TotalUsage.TotalTokens);
        Assert.True(result.TotalUsage.IsPartial);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(0.01m, cost.TotalCost);
        Assert.True(cost.IsPartial);
    }

    [Fact]
    public async Task Timed_out_pipeline_retains_completed_consumption()
    {
        var result = await new PipelineRuntime(new RuntimeEventDispatcher()).ExecuteAsync(
            "timeout",
            [
                new UsageAgent("first", "first", "model-a", 1, 1),
                new UsageAgent("interrupt", "interrupt", "model-a", 1, 1)
            ],
            new PipelineContext { Input = "input", CurrentOutput = "input" },
            new SequentialPipelineExecutionStrategy(new TimeoutRuntime()),
            new PipelineExecutionPolicy { Timeout = TimeSpan.FromSeconds(1) });

        Assert.False(result.Success);
        Assert.Equal(ExecutionStatus.TimedOut, result.Status);
        Assert.Equal("pipeline_timeout", Assert.Single(result.Errors).Code);
        Assert.Equal(2L, result.TotalUsage.TotalTokens);
        Assert.True(result.TotalUsage.IsPartial);
        var cost = Assert.IsType<AICost>(result.TotalCost);
        Assert.Equal(0.01m, cost.TotalCost);
        Assert.True(cost.IsPartial);
    }

    private sealed class TimeoutRuntime : IAgentExecutionRuntime
    {
        public async Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context, AgentExecutionContext executionContext,
            PipelineExecutionPolicy policy, CancellationToken cancellationToken = default)
        {
            if (agent.Name == "interrupt")
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new AgentExecutionResult
            {
                Success = true,
                Output = agent.Name,
                Usage = new AIUsage { PromptTokens = 1, CompletionTokens = 1 },
                Cost = new AICost { PromptCost = 0.01m }
            };
        }
    }

    private sealed class ThrowingRuntime : IAgentExecutionRuntime
    {
        public Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context, AgentExecutionContext executionContext,
            PipelineExecutionPolicy policy, CancellationToken cancellationToken = default)
            => agent.Name == "interrupt"
                ? Task.FromException<AgentExecutionResult>(new InvalidOperationException("interrupted"))
                : Task.FromResult(new AgentExecutionResult
                {
                    Success = true,
                    Output = agent.Name,
                    Usage = new AIUsage { PromptTokens = 1, CompletionTokens = 1 },
                    Cost = new AICost { PromptCost = 0.01m }
                });
    }

    private sealed class InterruptingRuntime(CancellationTokenSource cancellation) : IAgentExecutionRuntime
    {
        public Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context, AgentExecutionContext executionContext,
            PipelineExecutionPolicy policy, CancellationToken cancellationToken = default)
        {
            if (agent.Name == "interrupt")
            {
                cancellation.Cancel();
                return Task.FromCanceled<AgentExecutionResult>(cancellationToken);
            }

            return Task.FromResult(new AgentExecutionResult
            {
                Success = true,
                Output = agent.Name,
                Usage = new AIUsage { PromptTokens = 1, CompletionTokens = 1 },
                Cost = new AICost { PromptCost = 0.01m }
            });
        }
    }

    private sealed class AccountingRuntime : IAgentExecutionRuntime
    {
        public Task<AgentExecutionResult> ExecuteAsync(
            IAgent agent, PipelineContext context, AgentExecutionContext executionContext,
            PipelineExecutionPolicy policy, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AgentExecutionResult
            {
                Success = agent.Name != "failed",
                Output = agent.Name,
                Usage = new AIUsage { PromptTokens = 1, CompletionTokens = 1 },
                Cost = new AICost { PromptCost = 0.01m },
                Exception = agent.Name == "failed" ? new InvalidOperationException("failed") : null
            });
        }
    }

    private sealed class TestPricingCatalog(string scenario) : IModelPricingCatalog
    {
        public ModelPricing? GetPricing(string provider, string model)
        {
            if (scenario == "pricing-cancelled")
                throw new OperationCanceledException("Pricing lookup cancelled");

            if (scenario == "throwing")
                throw new InvalidOperationException("Pricing unavailable");

            return new ModelPricing
            {
                Provider = provider,
                Model = model,
                InputPricePerMillionTokens = model == "model-b" ? 4m : 2m,
                OutputPricePerMillionTokens = model == "model-b" ? 4m : 2m
            };
        }
    }

    private sealed class UsageAgent : IAgent
    {
        private readonly string _response;
        private readonly string _model;
        private readonly long _promptTokens;
        private readonly long _completionTokens;
        private readonly decimal? _cost;

        public UsageAgent(
            string name,
            string response,
            string model,
            long promptTokens,
            long completionTokens,
            decimal? cost = null)
        {
            Name = name;
            _response = response;
            _model = model;
            _promptTokens = promptTokens;
            _completionTokens = completionTokens;
            _cost = cost;
        }

        public string Name { get; }

        public Task<AgentResponse> RunAsync(
            string input,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(
                new AgentResponse
                {
                    Text = _response,

                    Model = _model,
                    Cost = _cost is decimal amount ? new AICost { ReportedTotalCost = amount, Source = AICostSource.ProviderReported } : null,

                    Usage = new AIUsage
                    {
                        Provider = "TestProvider",
                        Model = _model,
                        PromptTokens = _promptTokens,
                        CompletionTokens = _completionTokens
                    }
                });
        }

        public async IAsyncEnumerable<string> StreamAsync(
            string input,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return _response;

            await Task.CompletedTask;
        }
    }
}
