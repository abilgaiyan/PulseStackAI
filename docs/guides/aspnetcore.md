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
| `GET /api/support/health` | Prepares the application without calling a model. `200` when ready, `503` otherwise. |

## Status codes

- A step that fails is a normal result: `200` with `success: false` and an `error` text.
- `400` means the input was missing or longer than `MaxInputLength` (default 65536 characters).
- `500` means the application could not run. The cause is logged; the response carries a `traceId` only.

`MapPulseStackApp` returns the route group, so authentication, CORS and rate limiting use the usual ASP.NET Core calls. The endpoint does not authenticate callers by itself.

Streaming responses (server-sent events) are planned as the next change.
