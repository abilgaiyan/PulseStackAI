using FluentAssertions;
using PulseStack.Agents.Runtime.Tools;
using Xunit;

namespace PulseStack.Tests.Agents;

public sealed class ToolCallTextFilterTests
{
    private static (string Released, int Withheld) Run(params string[] chunks)
    {
        var filter = new ToolCallTextFilter();
        var released = string.Concat(chunks.Select(filter.Append)) + filter.Complete();
        return (released, filter.WithheldToolCalls);
    }

    [Fact]
    public void Plain_text_passes_through_per_chunk()
    {
        var filter = new ToolCallTextFilter();

        filter.Append("Hello ").Should().Be("Hello ");
        filter.Append("world").Should().Be("world");
        filter.Complete().Should().BeEmpty();
    }

    [Fact]
    public void Tool_call_split_across_chunks_is_withheld_and_prose_is_kept()
    {
        var (released, withheld) = Run("Let me check. {\"tool\":\"calc", "ulator\",\"input\":\"5 * 5\"}", " Done.");

        released.Should().Be("Let me check.  Done.");
        withheld.Should().Be(1);
    }

    [Fact]
    public void Prose_before_the_brace_is_released_immediately()
    {
        var filter = new ToolCallTextFilter();

        filter.Append("Checking now {\"tool\":").Should().Be("Checking now ");
    }

    [Fact]
    public void Json_that_is_not_a_tool_call_is_released_unchanged_once_it_closes()
    {
        var filter = new ToolCallTextFilter();

        filter.Append("{\"name\":").Should().BeEmpty();
        filter.Append("\"Ada\"} thanks").Should().Be("{\"name\":\"Ada\"} thanks");
        filter.WithheldToolCalls.Should().Be(0);
    }

    [Fact]
    public void Braces_inside_json_strings_do_not_close_the_object()
    {
        var (released, withheld) = Run("{\"tool\":\"echo\",\"input\":\"a } b\"}", " ok");

        released.Should().Be(" ok");
        withheld.Should().Be(1);
    }

    [Fact]
    public void Two_calls_are_both_withheld()
    {
        var (released, withheld) = Run("{\"tool\":\"a\",\"input\":\"1\"}{\"tool\":\"b\",\"input\":\"2\"}");

        released.Should().BeEmpty();
        withheld.Should().Be(2);
    }

    [Fact]
    public void An_object_that_never_closes_is_released_as_plain_text_on_complete()
    {
        var filter = new ToolCallTextFilter();

        filter.Append("before {oops").Should().Be("before ");
        filter.Complete().Should().Be("{oops");
    }

    [Fact]
    public void Released_text_plus_withheld_calls_reassemble_the_original_without_the_calls()
    {
        const string call = "{\"tool\":\"calculator\",\"input\":{\"x\":1}}";
        var original = $"A {call} B";

        for (var split = 1; split < original.Length; split++)
        {
            var (released, withheld) = Run(original[..split], original[split..]);

            released.Should().Be("A  B", $"split at {split}");
            withheld.Should().Be(1, $"split at {split}");
        }
    }
}
