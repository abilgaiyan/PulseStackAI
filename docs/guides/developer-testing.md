# Test PulseStackAI Applications Offline

> Use scripted model responses to exercise the existing Agent, Workflow and persisted application execution paths without a live LLM provider or provider credentials.

F04 developer testing support is distributed in the existing `PulseStack.Core` package under `PulseStack.Core.Testing`. It does not introduce another NuGet package or a separate application runtime.

Use this guide alongside the [declarative application guide](declarative-application.md), [execution accounting guide](execution-accounting.md) and [development package guide](development-packages.md).

## 1. Start with a scripted chat client

`ScriptedChatClient` implements Microsoft.Extensions.AI's `IChatClient`. It consumes one scripted response per reached request.

```csharp
using Microsoft.Extensions.AI;
using PulseStack.Core.Testing;

using var client = new ScriptedChatClient(["inspection complete", "review approved"]);

ChatMessage[] messages = [new(ChatRole.User, "inspect press")];

var response = await client.GetResponseAsync(messages);
// response.Text == "inspection complete"

var requests = client.Requests;
// requests[0].Messages contains "inspect press"
// client.RemainingResponses == 1
```

The constructor snapshots the supplied text sequence. Each client has independent script state. Ordinary and streaming requests share that client's response sequence; streaming consumes a response when enumeration begins, not when the enumerable is obtained.

`Requests` exposes read-only snapshots of recorded message text, temperature, maximum output tokens and whether a consumed request was streaming. It does not record every provider option, message role or structured input content. Keep test inputs non-sensitive: the client retains captured message text.

An exhausted script signals an `InvalidOperationException`, rather than inventing a response. A disposed client rejects execution. Cancellation observed before consumption leaves the script unchanged; a failure or cancellation after consumption does not put the consumed response back.

Response consumption is synchronized, but assignment of responses to concurrent callers depends on arrival order. For deterministic parallel workflows, arrange independent scripts and avoid assumptions about which concurrent request arrives first.

## 2. Script usage, structured responses and controlled failures

For richer responses, supply factories rather than only text:

```csharp
using Microsoft.Extensions.AI;
using PulseStack.Core.Testing;

using var client = ScriptedChatClient.FromResponses(
[
    () => throw new TimeoutException("scripted transient failure"),
    () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "inspection complete"))
    {
        Usage = new UsageDetails
        {
            InputTokenCount = 5,
            OutputTokenCount = 2,
            TotalTokenCount = 7
        }
    }
]);
```

The first reached request consumes its factory and throws; a subsequent request can consume the next response. The scripted client does not retry on its own. The Agent or Workflow execution path under test decides whether a subsequent attempt is allowed.

Factories are invoked outside the response-queue lock. Supply fresh, valid responses and keep factory side effects safe for the chosen execution pattern.

Structured `ChatMessage` content is supported, including `FunctionCallContent`. Streaming emits message-level updates and a usage-content update when usage is present. It is not a simulator for provider-specific token timings, arbitrary streamed chunks or transport failures.

The runtime's existing usage and failure contracts remain authoritative. A successful response can report explicit usage; a failed attempt without usage is unavailable, not zero-token evidence. Aggregated usage can therefore be partial. Do not manufacture a monetary cost for an offline scripted response.

## 3. Register a scripted model with the normal services

The public composition extension registers a model-catalog source and a chat-client factory:

```csharp
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Testing;

var services = new ServiceCollection();
services.AddPulseStack();
services.AddPulseStackAgents();
services.AddPulseStackWorkflows();

services.UseScriptedModel("offline",
    () => new ScriptedChatClient(["inspection complete"]));

await using var provider = services.BuildServiceProvider(
    new ServiceProviderOptions { ValidateScopes = true });

var model = provider.GetRequiredService<ModelAssetFactory>().Create(
    new ModelAssetOptions("Scripted", "offline"));
```

The Model Asset intentionally identifies provider `Scripted` and model `offline`. Use this reference when authoring the test Agent. For persisted authoring, use the explicit-identity overload as described in the [declarative application guide](declarative-application.md).

The extension supports one scripted model per service collection. Unknown model names, duplicate scripted registrations and a null client returned by the factory are rejected. The supplied factory must create a **fresh client for each realization**; the framework does not clone a previously returned client.

This is explicit test-model selection. It does not silently replace a production Model Asset's provider/model identity, introduce a configured-provider alias, require a real-provider registration or support provider-specific model configuration.

## 4. Execute a persisted test application

Use the same public application lifecycle as for a live provider:

1. Compose file-backed or in-memory AI Asset storage, catalog and graph loading, together with the Core, Agent and Workflow services and the scripted model registration.
2. Author stable test Model, Agent, Workflow and Project identities. Use `DurableWorkflowStep.Run` and, for retry tests, `DurableWorkflowStep.Retry` with explicit step identities.
3. Map and store **all** definitions, then publish **all** definitions. Use the scripted model's reference in the test graph.
4. Invoke by the persisted Project key through a scoped `IApplicationOperation`.
5. Assert the application outcome, final output, step results, token usage and consumed requests.

For example, with a configured provider and persisted Project key:

```csharp
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Invocation.Application;

await using var scope = provider.CreateAsyncScope();
var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>();

var outcome = await operation.ExecuteAsync(
    projectKey,
    new ApplicationInvocationRequest("inspect press"));

if (outcome is ApplicationOperationResult.InvocationOutcome invocation)
{
    Console.WriteLine(invocation.Result.Success);
    Console.WriteLine(invocation.Result.FinalOutput);
    Console.WriteLine(invocation.Result.Usage?.TotalTokens);
}
```

For file-backed tests, dispose the authoring provider, build another provider against the same storage/catalog directories and supply the scripted model registration again. The response factories are configuration of the executing test process, not persisted AI Asset content.

A two-attempt retry with a failing first factory and a successful second factory should finish successfully with the reported successful-attempt usage, marked partial when the failed attempt had no usage. Exhaustion preserves the terminal unsuccessful step outcome. Active invocation cancellation propagates separately; a later integrated execution of the same persisted Project key prepares a fresh application and script.

Test application business behavior, rather than duplicating internal runtime stages. Existing failure, cancellation and accounting contracts continue to apply.

### Test explicit preparation and sequential reuse

Resolve `IApplicationPreparer` and `IApplicationInvoker` in the same live execution scope. The scripted client factory can be reached during preparation, but its recorded requests must remain empty and its responses unconsumed until invocation. For example, with a one-Agent persisted test application and a fresh client per realization:

```csharp
await using var preparationScope = provider.CreateAsyncScope();
var preparer = preparationScope.ServiceProvider.GetRequiredService<IApplicationPreparer>();
var invoker = preparationScope.ServiceProvider.GetRequiredService<IApplicationInvoker>();

var outcome = await preparer.PrepareAsync(projectKey);
if (outcome is not ApplicationPreparationResult.Success prepared)
    throw new InvalidOperationException($"Preparation failed: {outcome}");

var first = await invoker.InvokeAsync(prepared.Application,
    new ApplicationInvocationRequest("inspect press"));
var second = await invoker.InvokeAsync(prepared.Application,
    new ApplicationInvocationRequest("inspect lathe"));
```

Supply sufficient scripted responses for both invocations. Assert the request count before and after each invocation, independent outputs/usage, and independent clients for separate preparations. The same prepared instance retains its script position; fresh invocation contexts do not reset it. Same-instance overlapping calls are rejected. In-flight cancellation releases invocation occupancy, but does not restore a consumed scripted response.

See the [declarative application guide](declarative-application.md#11-alternatively-prepare-once-and-invoke-explicitly) for lifetime and outcome handling.

## 5. Verify the exact NuGet consumer path

The source regression cases are in [Scripted testing tests](../../tests/PulseStack.Tests/Testing/). To exercise the separate-package consumer gate, first produce development packages from a clean committed checkout:

```powershell
./scripts/Pack-Packages.ps1 -ProductionKind Development
```

Then supply the exact `package-production.json` path printed by production:

```powershell
./scripts/tests/ScriptedPackageConsumer.Conformance.ps1 -ManifestPath "<staging>/package-production.json"
```

The probe publishes the verified artifact set into a private temporary directory feed, creates an independent .NET 10 consumer with exact NuGet version ranges and an isolated package cache, verifies the restored framework package hashes, and runs definition authoring/storage/publication and execution in separate OS processes. The execution process exercises integrated execution and explicit preparation plus invocation using the persisted key, verifying that application preparation consumes no scripted requests. It uses the `PulseStack.Abstractions`, `PulseStack.Core` and `PulseStack.Agents` packages directly with no project references or internal APIs.

The probe permits NuGet.org access for third-party dependency restore. Execution uses no live LLM provider, provider credentials or model network calls. Temporary consumer files are removed when the probe exits. The framework CI runs this gate after package production.

## Scope and limitations

F04 verifies the scripted client, model composition, ordinary Agent execution, text-based tool-loop execution, accounting, failure diagnostics, persisted sequential Workflow execution, retry/cancellation outcomes, and exact-package application restart execution. F05 extends this evidence with non-invoking preparation, explicit invocation, sequential reuse, independent preparations, cancellation and same-instance overlap rejection; the exact-package gate also verifies the explicit public path.

It does not replace provider integration tests, guarantee live-model answers, implement native function-call execution, force a production model identity override, simulate network timing, or supply arbitrary concurrent response ordering. Tools or other application dependencies that perform I/O must be configured independently for an offline test.
