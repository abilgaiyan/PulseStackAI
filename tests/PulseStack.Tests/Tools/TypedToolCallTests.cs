using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Runtime;
using PulseStack.Agents.Runtime.Diagnostics;
using ToolCallParser = PulseStack.Agents.Runtime.Tools.ToolCallParser;
using PulseStack.Core.Security;
using PulseStack.Core.Testing;
using PulseStack.Core.Tools;
using Xunit;

namespace PulseStack.Tests.Tools;

public sealed class TypedToolCallTests
{
    public enum Priority { Low, High }

    public sealed record Address(string City, string? Line2);

    public sealed record LookupRequest(
        string InvoiceId,
        int? Limit,
        Priority Priority,
        string[] Tags,
        List<int> Numbers,
        Address Shipping,
        Dictionary<string, string> Extra);

    public sealed record LookupResult(string Status);

    private static ChatResponse Response(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    [Fact]
    public void Parser_reads_string_input_like_before()
    {
        var call = Assert.Single(ToolCallParser.Extract("""Sure. {"tool":"calculator","input":"5 * 5"} done"""));
        Assert.Equal("calculator", call.Tool);
        Assert.Equal("5 * 5", call.Input);
    }

    [Fact]
    public void Parser_passes_object_input_as_raw_json()
    {
        var call = Assert.Single(ToolCallParser.Extract(
            """{"tool":"lookup","input":{"invoiceId":"INV-1","nested":{"a":1}}}"""));
        Assert.Equal("lookup", call.Tool);
        Assert.Equal("""{"invoiceId":"INV-1","nested":{"a":1}}""", call.Input);
    }

    [Fact]
    public void Parser_handles_braces_inside_strings_and_code_fences()
    {
        var text = "```json\n{\"tool\":\"echo\",\"input\":\"a } b { c\"}\n```";
        var call = Assert.Single(ToolCallParser.Extract(text));
        Assert.Equal("a } b { c", call.Input);
    }

    [Fact]
    public void Parser_finds_several_calls_and_ignores_other_json()
    {
        var calls = ToolCallParser.Extract(
            """{"unrelated":true} {"tool":"a","input":"1"} text {"tool":"b","input":{"x":1}}""");
        Assert.Equal(new[] { "a", "b" }, calls.Select(c => c.Tool).ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("no json here")]
    [InlineData("""{"tool":"broken","input":""")]
    [InlineData("""{"tool":42,"input":"x"}""")]
    public void Parser_returns_nothing_for_non_calls(string text)
        => Assert.Empty(ToolCallParser.Extract(text));

    [Fact]
    public void Schema_describes_enums_arrays_nested_objects_and_optional_fields()
    {
        var tool = new DelegateTool<LookupRequest, LookupResult>(
            "lookup", "Looks up an invoice.", (_, _) => Task.FromResult(new LookupResult("ok")));
        var schema = tool.InputSchema;
        var properties = schema["properties"]!.AsObject();

        Assert.Equal("string", (string?)properties["invoiceId"]!["type"]);
        Assert.Equal("integer", (string?)properties["limit"]!["type"]);
        Assert.Equal(new[] { "Low", "High" },
            properties["priority"]!["enum"]!.AsArray().Select(n => (string?)n).ToArray());
        Assert.Equal("array", (string?)properties["tags"]!["type"]);
        Assert.Equal("string", (string?)properties["tags"]!["items"]!["type"]);
        Assert.Equal("integer", (string?)properties["numbers"]!["items"]!["type"]);
        Assert.Equal("string", (string?)properties["shipping"]!["properties"]!["city"]!["type"]);
        Assert.Equal("object", (string?)properties["extra"]!["type"]);

        var required = schema["required"]!.AsArray().Select(n => (string?)n).ToArray();
        Assert.Contains("invoiceId", required);
        Assert.DoesNotContain("limit", required);
        var shippingRequired = properties["shipping"]!["required"]!.AsArray().Select(n => (string?)n).ToArray();
        Assert.Contains("city", shippingRequired);
        Assert.DoesNotContain("line2", shippingRequired);
    }

    [Fact]
    public async Task Agent_calls_typed_tool_with_object_input_and_model_sees_the_schema()
    {
        using var client = ScriptedChatClient.FromResponses([
            () => Response("""{"tool":"lookupInvoice","input":{"invoiceId":"INV-7"}}"""),
            () => Response("Invoice INV-7 is paid.")]);

        var registry = new ToolRegistry();
        registry.Register(new DelegateTool<InvoiceInput, InvoiceOutput>(
            "lookupInvoice", "Looks up an invoice.",
            (input, _) => Task.FromResult(new InvoiceOutput($"{input.InvoiceId} paid"))));

        var runtime = new AgentRuntime(client,
            new ToolExecutor(new AllowAllToolAuthorizationService()), null, null, registry,
            null, "offline", null, new RuntimeEventDispatcher(), provider: "Scripted");

        var result = await runtime.RunAsync(new PipelineContext { Input = "status?", CurrentOutput = "status?" });

        Assert.Equal("Invoice INV-7 is paid.", result.Text);
        Assert.Contains(client.Requests[0].Messages, m => m.Contains("Input schema (JSON)", StringComparison.Ordinal));
        Assert.Contains(client.Requests[1].Messages, m => m.Contains("INV-7 paid", StringComparison.Ordinal));
    }

    public sealed record InvoiceInput(string InvoiceId);

    public sealed record InvoiceOutput(string Status);

    public sealed record SnakeCaseInput(
        [property: JsonPropertyName("invoice_id")] string InvoiceId);

    [Fact]
    public async Task Schema_and_deserialization_honor_JsonPropertyName()
    {
        var tool = new DelegateTool<SnakeCaseInput, string>(
            "lookup", "Looks up an invoice.",
            (input, _) => Task.FromResult(input.InvoiceId));
        var schema = tool.InputSchema;

        Assert.NotNull(schema["properties"]!["invoice_id"]);
        Assert.Null(schema["properties"]!["invoiceId"]);

        var result = await tool.ExecuteAsync(new ToolExecutionContext
        {
            ToolName = "lookup",
            Input = """{"invoice_id":"INV-42"}"""
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("INV-42", result.Value);
    }

    [Fact]
    public void Parser_rejects_calls_without_explicit_input()
        => Assert.Empty(ToolCallParser.Extract("""{"tool":"lookup"}"""));
}
