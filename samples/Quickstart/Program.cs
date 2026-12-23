using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Testing;

// 1. Define a typed tool with zero boilerplate.
var lookupInvoice = new DelegateTool<InvoiceRequest, InvoiceSummary>(
    name: "LookupInvoice",
    description: "Retrieves an invoice summary by invoice ID.",
    handler: (request, _) => Task.FromResult(
        new InvoiceSummary(request.InvoiceId, "Contoso Ltd", 4500m, "USD", "Approved")),
    category: "ERP",
    tags: ["invoice", "erp"]);

// 2. Register core services and the tool.
var services = new ServiceCollection()
    .AddPulseStack()
    .AddSingleton<ITool>(lookupInvoice);

await using var provider = services.BuildServiceProvider(
    new ServiceProviderOptions { ValidateScopes = true });

// 3. Look up and execute the tool via IToolRegistry.GetByName.
var registry = provider.GetRequiredService<IToolRegistry>();
var tool = registry.GetByName("LookupInvoice")
    ?? throw new InvalidOperationException("LookupInvoice tool was not registered.");

var toolResult = await tool.ExecuteAsync(new ToolExecutionContext
{
    ToolName = tool.Name,
    Input = """{"invoiceId":"INV-1001"}"""
});
Console.WriteLine($"Tool result ({toolResult.IsSuccess}): {toolResult.Value}");

// 4. Exercise chat execution offline with ScriptedChatClient (no API key needed).
using var client = new ScriptedChatClient([
    "Invoice INV-1001 from Contoso Ltd for 4,500 USD is approved."
]);

var response = await client.GetResponseAsync([
    new ChatMessage(ChatRole.User, "Check the status of invoice INV-1001.")
]);

Console.WriteLine($"Model response: {response.Text}");
Console.WriteLine($"Expected schema: {lookupInvoice.InputSchema.ToJsonString()}");

internal sealed record InvoiceRequest(string InvoiceId);
internal sealed record InvoiceSummary(string InvoiceId, string Vendor, decimal Amount, string Currency, string Status);
