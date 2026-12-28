# Hosting an application over HTTP

`PulseStack.AspNetCore` maps an application declared with `AddPulseStackApp` to HTTP endpoints.

> Status: in the repository, not yet part of the published package set.

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPulseStackApp("Support", app => app
    .Model("default", "OpenAI", "gpt-4o-mini")
    .Agent("Support", agent => agent.Model("default").Instructions("Answer customer questions."))
    .Run("Support"));

var web = builder.Build();

web.MapPulseStackApp("/api/support")
   .RequireAuthorization();

web.Run();
```

| Endpoint | Behaviour |
| --- | --- |
| `POST /api/support` with `{ "input": "..." }` | Runs the application and returns `success`, `output`, `error`, `usage`, `cost` and `durationMs`. |
| `POST /api/support/stream` with the same body | Streams progress as server-sent events. Add `?text=true` to include the model's text as it is generated. |
| `GET /api/support/health` | Prepares the application without calling a model. `200` when ready, `503` otherwise. |

## Status codes

- A step that fails is a normal result: `200` with `success: false` and an `error` text.
- `400` means the input was missing or longer than `MaxInputLength` (default 65536 characters).
- `500` means the application could not run. The cause is logged; the response carries a `traceId` only.

`MapPulseStackApp` returns the route group, so authentication, CORS and rate limiting use the usual ASP.NET Core calls. The endpoint does not authenticate callers by itself.

## Streaming events

`POST /api/support/stream` answers `text/event-stream`. Each event has a name and a JSON payload:

| Event | Payload |
| --- | --- |
| `workflow-started` | `workflow`, `stepCount` |
| `step-started` | `step`, `stepKind`, `parent` |
| `step-completed` | `step`, `stepKind`, `parent`, `success`, `durationMs`, `error` |
| `text-delta` | `step`, `parent`, `attempt`, `turn`, `text` (only with `?text=true`) |
| `model-turn-completed` | `step`, `parent`, `attempt`, `turn`, `toolCalls` (only with `?text=true`) |
| `attempt-discarded` | `step`, `parent`, `attempt`, `reason`: drop the text of that attempt (only with `?text=true`) |
| `completed` | `success`, `output`, `error`, `usage`, `cost`, `durationMs`. Always the last event of a finished run. |
| `error` | `message`, `traceId`. The run itself failed; the cause is logged. |

Every payload also has a `timestamp`. Missing or over-long input is rejected with `400` before streaming starts. Once streaming has started the status is already `200`, so a failure arrives as an `error` event. If the client disconnects, the run is cancelled.

Browser example:

```javascript
const response = await fetch("/api/support/stream?text=true", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ input: "Where is my order?" })
});
// Read response.body as an event stream; EventSource cannot send a POST body.
```

## Serving tools to MCP clients

The same application can be offered to other programs over [MCP](https://modelcontextprotocol.io) (for example an IDE assistant or another agent), over HTTP:

```csharp
builder.Services.AddPulseStackMcpServer(mcp => mcp
    .Tools<InvoiceTools>()                                   // the [Tool] methods of this class
    .App("ask_support", "Answers customer support questions.")); // the whole application as one tool

builder.Services.AddAuthentication(/* your scheme */);
builder.Services.AddAuthorization(o => o.AddPolicy("McpClients", p => p.RequireAuthenticatedUser()));

app.UseAuthentication();
app.UseAuthorization();
app.MapPulseStackMcp("/mcp", group => group.RequireAuthorization("McpClients"));
```

An MCP endpoint lets a remote program run code, so it is closed unless you open it deliberately:

- **Only what you list is offered.** `Tools<T>()`, `Tool(name)` and `App(name, description)` are the whole menu. Nothing else registered in the application is reachable.
- **It must be secured.** `MapPulseStackMcp` takes a callback that protects the endpoint. Without one, mapping fails at startup; a callback that adds no `RequireAuthorization(...)` leaves the endpoint unable to serve any request. `AllowAnonymous()` in the options opts out, on purpose and visibly. The host must call `UseAuthentication()` and `UseAuthorization()`.
- **Tools run through the framework's tool authorization.** The caller's claims become the `SecurityContext` your `IToolAuthorizationService` sees (user id from `sub` or the name identifier, tenant from `tenant_id` or `tid`, roles, and scopes from `scope` or `scp`). The default service allows everything, so provide your own to restrict tools per caller.
- **Tools that change data are refused at startup** (marked `Delete`, destructive or `RequiresConfirmation`) unless you call `AllowDestructiveTools()`, because the caller is a program and nobody is there to confirm.
- **Browser origins are blocked.** A request with an `Origin` header that is not in `AllowOrigins(...)` gets 403, which stops web pages and DNS-rebinding attacks from reaching a server on a private network. Programs that are not browsers send no `Origin` and are not affected.
- The server is stateless: each request stands alone, with no session to hijack.

Add rate limiting and a request size limit with the usual ASP.NET Core middleware on the group. A failing tool reports its own message to the caller; anything unexpected is reported without its message.
