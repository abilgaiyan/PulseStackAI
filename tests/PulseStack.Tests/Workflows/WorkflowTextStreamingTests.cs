using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Workflows;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Composition;
using PulseStack.Agents.Runtime.Diagnostics;
using PulseStack.Core.Tools;
using PulseStack.Tests.TestInfrastructure;
using PulseStack.Tools.BuiltIn;
using Xunit;

namespace PulseStack.Tests.Workflows;

public sealed class WorkflowTextStreamingTests
{
    private static readonly WorkflowStreamOptions WithText = new() { IncludeTextDeltas = true };

    private static async Task<List<WorkflowProgressEvent>> CollectAsync(
        IWorkflowRuntime runtime, Workflow workflow, WorkflowStreamOptions? options = null)
    {
        var events = new List<WorkflowProgressEvent>();
        var stream = options is null
            ? runtime.ExecuteStreamAsync(workflow, new PipelineContext())
            : runtime.ExecuteStreamAsync(workflow, new PipelineContext(), options);
        await foreach (var progress in stream)
            events.Add(progress);
        return events;
    }

    [Fact]
    public async Task Text_deltas_concatenate_to_the_step_output_and_use_streaming_calls()
    {
        using var client = new ChunkedClient(new Turn("Hel", "lo ", "there."));
        var workflow = new Workflow("Flow").Add(AgentTestFactory.Create(client));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow, WithText);

        var deltas = events.OfType<TextDeltaProgress>().ToList();
        string.Concat(deltas.Select(d => d.Text)).Should().Be("Hello there.");
        deltas.Should().OnlyContain(d => d.Attempt == 0 && d.TurnIndex == 0);
        var completed = events.OfType<StepCompletedProgress>().Single();
        completed.Result.Output.Should().Be("Hello there.");
        events.OfType<ModelTurnCompletedProgress>().Single().ToolCallCount.Should().Be(0);
        client.StreamingCalls.Should().Be(1);
        client.NonStreamingCalls.Should().Be(0);
    }

    [Fact]
    public async Task Default_stream_has_no_text_events_and_does_not_use_streaming_calls()
    {
        using var client = new ChunkedClient(new Turn("Hello"));
        var workflow = new Workflow("Flow").Add(AgentTestFactory.Create(client));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow);

        events.OfType<TextDeltaProgress>().Should().BeEmpty();
        events.OfType<ModelTurnCompletedProgress>().Should().BeEmpty();
        client.StreamingCalls.Should().Be(0);
        client.NonStreamingCalls.Should().Be(1);
    }

    [Fact]
    public async Task Tool_turn_streams_its_prose_but_never_the_tool_call_json()
    {
        using var client = new ChunkedClient(
            new Turn("Checking. ", "{\"tool\":\"calc", "ulator\",\"input\":\"5 * 5\"}"),
            new Turn("The result", " is 25."));
        var registry = new ToolRegistry();
        registry.Register(new CalculatorTool());
        var workflow = new Workflow("Flow").Add(AgentTestFactory.Create(client, registry));

        var events = await CollectAsync(WorkflowTestRuntimeFactory.Create(), workflow, WithText);

        var deltas = events.OfType<TextDeltaProgress>().ToList();
        string.Concat(deltas.Where(d => d.TurnIndex == 0).Select(d => d.Text)).Should().Be("Checking. ");
        string.Concat(deltas.Where(d => d.TurnIndex == 1).Select(d => d.Text)).Should().Be("The result is 25.");
        deltas.Select(d => d.Text).Should().NotContain(t => t.Contains("tool", StringComparison.Ordinal));
        events.OfType<ModelTurnCompletedProgress>().Select(t => (t.TurnIndex, t.ToolCallCount))
            .Should().Equal((0, 1), (1, 0));
        events.OfType<StepCompletedProgress>().Single().Result.Output.Should().Be("The result is 25.");
    }

    [Fact]
    public async Task Streaming_and_plain_runs_report_the_same_usage_and_output()
    {
        using var plainClient = new ChunkedClient(new Turn("same ", "answer"));
        using var streamClient = new ChunkedClient(new Turn("same ", "answer"));
        var runtime = WorkflowTestRuntimeFactory.Create();

        var plain = await runtime.ExecuteAsync(
            new Workflow("Flow").Add(AgentTestFactory.Create(plainClient)), new PipelineContext());
        var streamed = (await CollectAsync(
            runtime, new Workflow("Flow").Add(AgentTestFactory.Create(streamClient)), WithText))
            .OfType<WorkflowCompletedProgress>().Single().Result;

        streamed.FinalOutput.Should().Be(plain.FinalOutput);
        streamed.Steps[0].Usage.Should().NotBeNull();
        streamed.Steps[0].Usage!.TotalTokens.Should().Be(plain.Steps[0].Usage!.TotalTokens);
    }

    [Fact]
    public async Task Failed_attempt_is_discarded_and_the_retry_streams_with_a_new_attempt_number()
    {
        using var client = new ChunkedClient(
            new Turn("partial", " text") { FailAfterChunks = true },
            new Turn("clean answer"));
        var agent = AgentTestFactory.Create(client);
        var runtime = new AgentRuntime(new RuntimeEventDispatcher());
        var context = new PipelineContext { Input = "hi", CurrentOutput = "hi" };
        var execution = new AgentExecutionContext(context, [], CancellationToken.None, agent);
        var channel = Channel.CreateUnbounded<WorkflowProgressEvent>();

        AgentExecutionResult result;
        using (WorkflowProgressSink.Begin(channel.Writer, WithText))
        {
            WorkflowProgressSink.EnterStep("Step");
            result = await runtime.ExecuteAsync(
                agent, context, execution, new PipelineExecutionPolicy { MaxRetries = 1 });
        }

        channel.Writer.Complete();
        var events = new List<WorkflowProgressEvent>();
        await foreach (var progress in channel.Reader.ReadAllAsync())
            events.Add(progress);

        result.Success.Should().BeTrue();
        result.Output.Should().Be("clean answer");
        var discarded = events.OfType<AttemptDiscardedProgress>().Single();
        discarded.Attempt.Should().Be(0);
        discarded.StepName.Should().Be("Step");
        events.OfType<TextDeltaProgress>().Where(d => d.Attempt == 0).Select(d => d.Text)
            .Should().Equal("partial", " text");
        events.OfType<TextDeltaProgress>().Where(d => d.Attempt == 1).Select(d => d.Text)
            .Should().Equal("clean answer");
        events.IndexOf(discarded).Should().BeGreaterThan(events.IndexOf(events.OfType<TextDeltaProgress>().First()));
    }

    private sealed record Turn(params string[] Chunks)
    {
        public bool FailAfterChunks { get; init; }
    }

    private sealed class ChunkedClient(params Turn[] turns) : IChatClient
    {
        private readonly Queue<Turn> _turns = new(turns);

        public int StreamingCalls { get; private set; }

        public int NonStreamingCalls { get; private set; }

        private static UsageDetails Usage() =>
            new() { InputTokenCount = 5, OutputTokenCount = 2, TotalTokenCount = 7 };

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            NonStreamingCalls++;
            var turn = _turns.Dequeue();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(turn.Chunks)))
            {
                Usage = Usage()
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            StreamingCalls++;
            var turn = _turns.Dequeue();
            foreach (var chunk in turn.Chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate { Role = ChatRole.Assistant, Contents = [new TextContent(chunk)] };
                await Task.Yield();
            }

            if (turn.FailAfterChunks)
                throw new InvalidOperationException("provider failed mid-stream");

            yield return new ChatResponseUpdate { Contents = [new UsageContent(Usage())] };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
