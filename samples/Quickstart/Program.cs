using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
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

// 5. Run a whole application offline. AddPulseStackApp declares agents and steps in code,
//    builds and publishes the definitions, and runs them. With a real provider you would call
//    UseOpenRouter(...) (or another provider) and name that provider in Model(...) instead.
var appServices = new ServiceCollection()
    .UseScriptedModel("offline", () => new ScriptedChatClient([
        "Invoice INV-1001 is approved and ready for payment."
    ]))
    .AddPulseStackApp("Invoice Check", app => app
        .Agent("Reviewer", agent => agent
            .Model("Scripted", "offline")
            .Instructions("Summarize the status of the invoice in one sentence."))
        .Run("Reviewer"));

await using var appProvider = appServices.BuildServiceProvider();
var invoiceApp = appProvider.GetRequiredService<IPulseStackApp>();

var appResult = await invoiceApp.RunAsync("Check the status of invoice INV-1001.");
Console.WriteLine(appResult.Success
    ? $"Application result: {appResult.Output}"
    : $"Application failed: {appResult.Error}");

// 6. Stream the same application. StreamTextAsync yields the model's text as it is generated;
//    StreamAsync(input, new WorkflowStreamOptions { IncludeTextDeltas = true }) also reports each
//    step starting and finishing. The scripted model here answers in one piece, a real provider
//    sends many small chunks.
await using var streamProvider = new ServiceCollection()
    .UseScriptedModel("offline", () => new ScriptedChatClient([
        "Invoice INV-1001 is approved and ready for payment."
    ]))
    .AddPulseStackApp("Invoice Stream", app => app
        .Agent("Reviewer", agent => agent
            .Model("Scripted", "offline")
            .Instructions("Summarize the status of the invoice in one sentence."))
        .Run("Reviewer"))
    .BuildServiceProvider();

Console.Write("Streamed: ");
await foreach (var text in streamProvider.GetRequiredService<IPulseStackApp>()
    .StreamTextAsync("Check the status of invoice INV-1001."))
{
    Console.Write(text);
}

Console.WriteLine();

internal sealed record InvoiceRequest(string InvoiceId);
internal sealed record InvoiceSummary(string InvoiceId, string Vendor, decimal Amount, string Currency, string Status);
