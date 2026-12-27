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
