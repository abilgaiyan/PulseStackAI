# Support.Web

A customer-support assistant that answers from the Markdown files in `faq/`, served as a web API and, optionally, as an MCP server. It shows `PulseStack.AspNetCore`, `PulseStack.Knowledge` (saved index) and the MCP server together in about 80 lines of `Program.cs`.

```bash
dotnet run --project samples/Support.Web                       # offline: scripted model, no API key
OPENAI_API_KEY=... dotnet run --project samples/Support.Web    # real model and embeddings
SUPPORT_MCP_KEY=secret dotnet run --project samples/Support.Web  # also serves /mcp (send X-Api-Key)
```

Ask a question (bash, macOS, Linux):

```bash
curl -X POST http://localhost:5000/api/support -H "Content-Type: application/json" \
     -d '{"input":"How long do refunds take?"}'
```

Ask a question (Windows PowerShell, where `curl` is not the real curl):

```powershell
Invoke-RestMethod -Method Post -Uri http://localhost:5000/api/support `
  -ContentType "application/json" `
  -Body '{"input":"How long do refunds take?"}'
```

Offline mode has no model: it returns the start of the FAQ text that retrieval found for your question, so you can see the knowledge index working without a key. With an OpenAI key the answer comes from the FAQ, and the chunks and embeddings are saved to `data/faq.knowledge.json`: edit a file in `faq/` and restart, and only that file is embedded again.

The sample's API has no authentication and the MCP endpoint uses a single shared key. Both are placeholders; see `docs/guides/aspnetcore.md` for securing them properly.
