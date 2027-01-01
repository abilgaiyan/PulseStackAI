// Episode 3: give the agent a tool, so it can look things up instead of guessing.
// With GROQ_API_KEY set it uses Groq; without a key it runs offline with a scripted model that calls the tool.
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using PulseStack.Providers.Groq.DependencyInjection;

var apiKey = Environment.GetEnvironmentVariable("GROQ_API_KEY");
var online = !string.IsNullOrWhiteSpace(apiKey);

var services = new ServiceCollection();

if (online)
    services.UseGroq(apiKey!);
else
    services.UseScriptedModel("offline", () => new ScriptedChatClient([
        """{"tool":"LookupOrder","input":{"OrderId":"A-1001"}}""",
        "Order A-1001 has shipped and will arrive on 5 January."
    ]));

services.AddPulseStackApp("orders", app => app
    .Model("assistant", online ? "Groq" : "Scripted", online ? "llama-3.3-70b-versatile" : "offline")
    .Agent("Helper", a => a
        .Model("assistant")
        .Instructions("You answer questions about orders. Use the LookupOrder tool; never guess a status.")
        .Tools<OrderTools>())
    .Run("Helper"));

await using var provider = services.BuildServiceProvider();
var result = await provider.GetRequiredService<IPulseStackApp>()
    .RunAsync("Where is order A-1001?");

Console.WriteLine(result.Success ? result.Output : result.Error);

public sealed record OrderRequest(string OrderId);

public sealed record OrderStatus(string OrderId, string Status, string Arrives);

public sealed class OrderTools
{
    // The description is what the model reads to decide when to call this. The parameter type is its input schema.
    [Tool("Looks up the status and delivery date of an order by its id.")]
    public Task<OrderStatus> LookupOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new OrderStatus(request.OrderId, "Shipped", "5 January"));
}
