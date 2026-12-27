using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Applications;

public sealed class PulseStackAppToolsTests
{
    public sealed record InvoiceRequest(string InvoiceId);

    public sealed record InvoiceStatus(string InvoiceId, string Status);

    public sealed class InvoiceTools
    {
        public int Calls { get; private set; }

        [Tool("Looks up the status of an invoice by id.")]
        public Task<InvoiceStatus> LookupInvoiceAsync(InvoiceRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new InvoiceStatus(request.InvoiceId, "paid"));
        }
    }

    public sealed class OtherInvoiceTools
    {
        [Tool("Another lookup.", Name = "LookupInvoice")]
        public static InvoiceStatus Lookup(InvoiceRequest request) => new(request.InvoiceId, "open");
    }

    private const string ToolCall = "{\"tool\":\"LookupInvoice\",\"input\":{\"InvoiceId\":\"INV-1001\"}}";

    private static void Scripted(PulseStackAgentBuilder agent)
        => agent.Model("Scripted", "offline").Instructions("Use the tools to answer.");

    [Fact]
    public async Task Agent_calls_a_declared_tool_class_and_answers_from_its_result()
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient([ToolCall, "INV-1001 is paid."]));
        services.AddPulseStackApp("Tools App", app => app
            .Agent("Support", agent => Scripted(agent.Tools<InvoiceTools>()))
            .Run("Support"));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("What is the status of INV-1001?");

        Assert.True(result.Success, result.Error);
        Assert.Equal("INV-1001 is paid.", result.Output);
        Assert.Equal(1, provider.GetRequiredService<InvoiceTools>().Calls);
    }

    [Fact]
    public async Task Two_agents_can_share_one_tool_class()
    {
        // Each agent gets its own scripted client, so both replay: tool call, then answer.
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient([ToolCall, "done"]));
        services.AddPulseStackApp("Shared Tools", app => app
            .Agent("First", agent => Scripted(agent.Tools<InvoiceTools>()))
            .Agent("Second", agent => Scripted(agent.Tools<InvoiceTools>()))
            .Run("First")
            .Run("Second"));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var result = await provider.GetRequiredService<IPulseStackApp>().RunAsync("go");

        Assert.True(result.Success, result.Error);
        Assert.Equal("done", result.Output);
        Assert.Equal(2, provider.GetRequiredService<InvoiceTools>().Calls);
    }

    [Fact]
    public void A_class_without_tool_methods_is_rejected_with_its_name()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Bad", app => app
                .Agent("A", agent => Scripted(agent.Tools<string>()))
                .Run("A")));

        Assert.Contains("String", exception.Message);
        Assert.Contains("[Tool]", exception.Message);
    }

    [Fact]
    public void The_same_tool_name_on_two_classes_is_rejected()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddPulseStackApp("Clash", app => app
                .Agent("A", agent => Scripted(agent.Tools<InvoiceTools>().Tools<OtherInvoiceTools>()))
                .Run("A")));

        Assert.Contains("LookupInvoice", exception.Message);
    }
}
