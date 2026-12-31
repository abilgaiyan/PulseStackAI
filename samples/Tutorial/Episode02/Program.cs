// Episode 2: a real model (Groq free tier), streamed, and how to switch provider.
// Set GROQ_API_KEY first. Free key: https://console.groq.com
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Agents.Applications;
using PulseStack.Providers.Groq.DependencyInjection;

var apiKey = Environment.GetEnvironmentVariable("GROQ_API_KEY")
    ?? throw new InvalidOperationException("Set the GROQ_API_KEY environment variable first.");

var services = new ServiceCollection();

services.UseGroq(apiKey);   // default model: llama-3.3-70b-versatile

// To switch provider, change the registration above and the provider and model on the next line.
services.AddPulseStackApp("hello", app => app
    .Model("assistant", "Groq", "llama-3.3-70b-versatile")
    .Agent("Helper", a => a
        .Model("assistant")
        .Instructions("Answer in one friendly sentence."))
    .Run("Helper"));

await using var provider = services.BuildServiceProvider();
var assistant = provider.GetRequiredService<IPulseStackApp>();

await foreach (var text in assistant.StreamTextAsync("Explain dependency injection to a new .NET developer."))
{
    Console.Write(text);
}

Console.WriteLine();
