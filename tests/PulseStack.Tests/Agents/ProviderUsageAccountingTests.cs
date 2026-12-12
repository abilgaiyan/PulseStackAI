using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Agents.Runtime;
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
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools);
        var result = await runtime.RunAsync(new PipelineContext { Input = "calculate", CurrentOutput = "calculate" });
        Assert.Equal("25", result.Text);
        Assert.Equal(2, client.Calls);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(missingIntermediateUsage ? 7L : 14L, usage.TotalTokens);
        Assert.Equal(missingIntermediateUsage, usage.IsPartial);
    }

    [Fact]
    public async Task Tool_loop_fallback_includes_all_four_responses()
    {
        using var client = new Client(false, 3);
        var tools = new ToolRegistry();
        tools.Register(new CalculatorTool());
        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, tools);
        var result = await runtime.RunAsync(new PipelineContext { Input = "calculate", CurrentOutput = "calculate" });
        Assert.Equal("25", result.Text);
        Assert.Equal(4, client.Calls);
        var usage = Assert.IsType<AIUsage>(result.Usage);
        Assert.Equal(28L, usage.TotalTokens);
        Assert.False(usage.IsPartial);
    }

    private sealed class Client(bool missingIntermediateUsage, int toolResponses = 1) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant,
                Calls <= toolResponses ? "{\"tool\":\"calculator\",\"input\":\"5 * 5\"}" : "25"));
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
