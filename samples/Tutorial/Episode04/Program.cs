// Episode 4: a workflow of several steps. Classify a support ticket, then branch.
// With GROQ_API_KEY set it uses Groq; without a key it runs offline with a rule-based stand-in model.
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Providers.Groq.DependencyInjection;

var apiKey = Environment.GetEnvironmentVariable("GROQ_API_KEY");
var online = !string.IsNullOrWhiteSpace(apiKey);

var services = new ServiceCollection();

if (online)
    services.UseGroq(apiKey!);
else
    OfflineTicketModel.Register(services);

services.AddPulseStackApp("triage", app => app
    .Model("assistant", online ? "Groq" : OfflineTicketModel.Provider, online ? "llama-3.3-70b-versatile" : OfflineTicketModel.Model)

    .Agent("Classifier", a => a
        .Model("assistant")
        .Instructions("Decide if the support ticket is URGENT or ROUTINE. " +
                      "Start your answer with URGENT or ROUTINE, then a colon, then repeat the ticket."))
    .Agent("Escalate", a => a
        .Model("assistant")
        .Instructions("Write a short note to the on-call engineer and tell the customer when to expect a call."))
    .Agent("Reply", a => a
        .Model("assistant")
        .Instructions("Write a short, friendly reply to the customer."))

    .Run("Classifier")
    .If(PulseStackCondition.OutputContains("urgent").IgnoreCase(), "Escalate", "Reply"));

await using var provider = services.BuildServiceProvider();
var triage = provider.GetRequiredService<IPulseStackApp>();

foreach (var ticket in new[] { "Our payments page is down for every customer.", "How do I change my invoice address?" })
{
    var result = await triage.RunAsync(ticket);
    Console.WriteLine($"Ticket: {ticket}");
    Console.WriteLine(result.Success ? result.Output : result.Error);
    Console.WriteLine();
}
