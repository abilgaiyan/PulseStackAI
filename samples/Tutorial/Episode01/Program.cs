// Episode 1: Hello, AI in .NET. Runs offline: no API key, no account.
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;

var services = new ServiceCollection();

services.UseScriptedModel("offline", () => new ScriptedChatClient(
    ["Your order ships tomorrow."]));

services.AddPulseStackApp("hello", app => app
    .Agent("Helper", a => a
        .Model("Scripted", "offline")
        .Instructions("Answer in one friendly sentence."))
    .Run("Helper"));

await using var provider = services.BuildServiceProvider();
var result = await provider.GetRequiredService<IPulseStackApp>()
    .RunAsync("Where is my order?");

Console.WriteLine(result.Success ? result.Output : result.Error);
