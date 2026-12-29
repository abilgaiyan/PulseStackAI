using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.AI;
using PulseStack.Agents.Applications;
using PulseStack.AspNetCore;
using PulseStack.Core.Testing;
using PulseStack.Knowledge;
using PulseStack.Providers.OpenAI.DependencyInjection;
using PulseStack.Support.Web;

// A customer-support assistant that answers from the files in ./faq, as a web API and as an MCP server.
//
//   dotnet run                                  offline: scripted model, no API key, for trying the wiring
//   OPENAI_API_KEY=... dotnet run               real model, real embeddings
//   SUPPORT_MCP_KEY=secret dotnet run           also serves the assistant to MCP clients on /mcp
//
// POST /api/support        {"input":"How long do refunds take?"}
// POST /api/support/stream the same, as server-sent events
// GET  /api/support/health
// POST /mcp                MCP endpoint, send header X-Api-Key (only when SUPPORT_MCP_KEY is set)

var builder = WebApplication.CreateBuilder(args);

var openAiKey = builder.Configuration["OPENAI_API_KEY"];
var online = !string.IsNullOrWhiteSpace(openAiKey);

var store = new JsonFileKnowledgeStore(Path.Combine(builder.Environment.ContentRootPath, "data", "faq.knowledge.json"));
var faq = Path.Combine(AppContext.BaseDirectory, "faq");

if (online)
    builder.Services.UseOpenAI(openAiKey!);
else
{
    builder.Services.UseScriptedModel("offline", () => new ScriptedChatClient([
        "This is the offline sample model. Set OPENAI_API_KEY to get real answers from the FAQ."
    ]));
    builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new OfflineEmbeddings());
}

builder.Services.AddPulseStackApp("Support", app => app
    .Knowledge("faq", k =>
    {
        k.FromFiles(faq, "*.md")
         .TopK(3)
         // The chunks and embeddings are saved, so a restart embeds only files that changed.
         .Store(store);

        if (online)
            k.Embeddings("OpenAI", "text-embedding-3-small");
    })
    .Agent("Support", agent => agent
        .Model(online ? "OpenAI" : "Scripted", online ? "gpt-4o-mini" : "offline")
        .Instructions("You are a customer support assistant. Answer only from the reference material. " +
                      "If it does not contain the answer, say you do not know and suggest contacting support.")
        .Knowledge("faq"))
    .Run("Support"));

var mcpKey = builder.Configuration["SUPPORT_MCP_KEY"];
if (!string.IsNullOrWhiteSpace(mcpKey))
{
    builder.Services
        .AddAuthentication(ApiKeyAuthenticationHandler.Scheme)
        .AddScheme<ApiKeyOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.Scheme, o => o.Key = mcpKey);
    builder.Services.AddAuthorization();
    builder.Services.AddPulseStackMcpServer(mcp => mcp
        .App("ask_support", "Answers customer support questions from the FAQ."));
}

var web = builder.Build();

if (!string.IsNullOrWhiteSpace(mcpKey))
{
    web.UseAuthentication();
    web.UseAuthorization();
    web.MapPulseStackMcp("/mcp", group => group.RequireAuthorization());
}

// Add RequireAuthorization(...) here before exposing the API beyond your machine.
web.MapPulseStackApp("/api/support");

web.MapGet("/", () => Results.Text(
    online
        ? "Support assistant. POST /api/support with {\"input\":\"...\"}."
        : "Support assistant (offline mode: set OPENAI_API_KEY for real answers). POST /api/support with {\"input\":\"...\"}."));

web.Run();
