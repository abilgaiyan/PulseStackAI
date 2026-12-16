# F05.1 — Application Preparation Contract and Repository Inventory

Status: F05.1–F05.6A implemented and feature-verified; final documentation and integration gate pending. Sections 1–6 retain the frozen baseline decisions; section 7 records delivery evidence.

Baseline: `5728d7a6583e3b2776df0801194a8bffa89a4b0a` (F04 merged by PR #77; main CI #149 passed).

## 1. Problem and disposition

At the baseline, the public consumer path, `IApplicationOperation.ExecuteAsync`, always loads, realizes and invokes one persisted Project. A caller that wants to prepare an application without running it had to coordinate the loader and realizer manually.

F05 separates **load + realize** from invocation at the consumer coordination boundary. It does not separate or replace the underlying stage authorities. In this slice, "preparation" means preparing an already stored and published Project for execution, not authoring, storing, publishing or evolving definitions.

Preparation is not application hosting, a durable prepared artifact, a cache or a new runtime engine.

## 2. Current repository authority

| Existing authority | Verified behavior at baseline |
| --- | --- |
| [IApplicationOperation](../../../src/PulseStack.Abstractions/Runtime/Application/IApplicationOperation.cs) and [ApplicationOperation](../../../src/PulseStack.Agents/Runtime/Application/ApplicationOperation.cs) | Coordinate graph loading, realization and invocation each time; preserve terminal outcomes, exception identity and cancellation token. |
| [ApplicationRealizer](../../../src/PulseStack.Core/Runtime/Realization/Application/ApplicationRealizer.cs) | Accepts the graph; binds the entry workflow using a graph-backed resolver; creates a new realized application. Does not invoke the workflow. |
| [RealizedApplication](../../../src/PulseStack.Abstractions/Runtime/Realization/Application/RealizedApplication.cs) | Already carries Project and entry-Workflow references and the exact composed Workflow. Constructor is internal. No separate prepared representation is required. |
| [ApplicationRealizationChainFactory](../../../src/PulseStack.Agents/Runtime/Realization/ApplicationRealizationChainFactory.cs) and [AgentComposer](../../../src/PulseStack.Agents/Runtime/Realization/AgentComposer.cs) | Realization can create a model client and bind tools, knowledge, memory and policies; it may retain a scoped tool executor. |
| [ApplicationInvoker](../../../src/PulseStack.Core/Runtime/Invocation/Application/ApplicationInvoker.cs) | Admits one active invocation per concrete realized application; creates a fresh PipelineContext, hands off to Workflow Runtime, and preserves primary failure/cancellation over release diagnostics. |
| [AgentServiceCollectionExtensions](../../../src/PulseStack.Agents/DependencyInjection/AgentServiceCollectionExtensions.cs) | Operation, realizer and realization chain are scoped; invoker and invocation coordination authority are singleton. |
| [ApplicationOperationTests](../../../tests/PulseStack.Tests/Runtime/Application/ApplicationOperationTests.cs) and [ApplicationOperationDependencyInjectionTests](../../../tests/PulseStack.Tests/Runtime/Application/ApplicationOperationDependencyInjectionTests.cs) | Prove stage ordering, exact outcomes and token propagation, repeated operation behavior and scoped DI. These remain regression authorities. |

The current architecture documents distinguish [realization](../../architecture/runtime-realization-architecture.md) from [invocation](../../architecture/application-operation.md).

## 3. Public contract decision

Introduce the additive consumer abstraction in the existing Abstractions package, namespace `PulseStack.Abstractions.Runtime.Application`:

```csharp
public interface IApplicationPreparer
{
    Task<ApplicationPreparationResult> PrepareAsync(
        AssetDefinitionKey projectKey,
        CancellationToken cancellationToken = default);
}
```

`ApplicationPreparationResult` is a closed result family, following the existing operation result pattern:

- `LoadOutcome`: exact non-success `AIAssetGraphLoadResult`. Null and graph-load success are rejected.
- `RealizationOutcome`: exact non-success `ApplicationRealizationResult`. Null and realization success are rejected.
- `Success`: the exact non-null `RealizedApplication` returned by the realizer, without wrapping it in a second runtime identity.

The caller uses the existing `IApplicationInvoker.InvokeAsync` for explicit subsequent invocation. Preparation accepts no invocation request and creates no invocation context.

## 4. Coordination and compatibility

The scoped default implementation delegates sequentially to `IAIAssetGraphLoader` and `IApplicationRealizer` with the same key, graph and cancellation token. A terminal stage outcome stops further progression. No stage exception is caught or reclassified; cancellation remains exceptional. Cancellation observation remains owned by the reached stage authorities; do not add a new early check that changes the existing integrated operation's behavior with custom stages.

Successful preparation performs no invocation, workflow execution or agent model request. Realization **may construct** a model client or perform existing dependency binding; this is not a promise that preparation performs no I/O or allocates no resources.

Refactor the default `IApplicationOperation` to use the preparer followed by the existing invoker. Keep its public signature and all existing `ApplicationOperationResult` variants. Map the preparation terminal outcome back to the matching operation variant using the exact underlying result. Success invokes the exact realized instance with the original request and token. Retain the existing per-call load/realize/invoke behavior; no implicit reuse or cache. A malformed custom preparer result is a contract failure, not an invented stage outcome.

Do not change graph-loading semantics, realization/Workflow composition, invocation admission/release, error precedence, accounting, persistence, asset identity or package topology.

## 5. Lifetime, reuse and mutation boundary

The preparation result exposes the already-existing realized application. Its use must remain within the lifetime of the service provider and preparation scope, using the matching invocation authority. In particular, the application can retain dependencies obtained through that scope.

Sequential explicit invocations of the same realized instance are permitted by the existing invocation contract; overlapping invocation of that instance is rejected. Separate preparations yield separate default realized instances. Application-level identity is not the invocation coordination key.

A fresh invocation context does not guarantee fresh agent-side state: a prepared instance may retain memory, scripted response position or other bound state. Its runtime Workflow also has an existing mutable construction surface. Callers must not mutate the composed workflow while it is used for invocation. F05 does not introduce cross-scope ownership, disposal semantics or a new immutability guarantee.

## 6. Implementation and proof gates

| Slice | Acceptance |
| --- | --- |
| F05.1 | Record baseline, repository inventory, contract and lifetime boundary; no production code. |
| F05.2 | Add public preparer and closed result contracts; constructor and result-algebra tests. |
| F05.3 | Add default scoped coordinator and DI composition; stage-ordering, exact reference/token propagation, terminal failures, exceptions, cancellation, registration and independence tests. |
| F05.4 | Refactor existing operation to coordinate through preparation; preserve all original stage and invocation semantics, including custom DI registration behavior. |
| F05.5 | Use a persisted F04 scripted application to prove preparation makes no model requests, explicit invocation, sequential reuse with fresh contexts, independent preparations, cancellation and same-instance overlap rejection. |
| F05.6 | Verify the public preparation path with exact development packages, reconcile current guides/architecture, perform cumulative review and integrate with green CI. |

Provider clients, tools and memory remain governed by existing realization and invocation behavior. Application authoring lifecycle automation, code-first facade, lifecycle ownership, cache/hosting and asset evolution remain separate roadmap concerns.

## 7. Delivery evidence

| Slice | Verified feature checkpoint | CI |
| --- | --- | --- |
| F05.1 | `c98db327ecf77d92565fdb12519c7d0164384500` | [#152](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49729426670) |
| F05.2 | `a0914eb3c21c977f77d4e48e06f1671036ada097` | [#155](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49758528801) |
| F05.3 | `a90a3f0dc71b9ec1207cabefa77c64be10ee8f13` | [#159](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49760325034) |
| F05.4 | `8c73a4dc19b09de28051e318097943c2dfc78c54` | [#162](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49761978765) |
| F05.5A | `5bb321ab22ab89d4db3330d9b93443cbddf14def` | [#163](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49768863715) |
| F05.5B | `d9c4502595c132013ffa08fa9cf644f3a160ec44` | [#164](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49769541503) |
| F05.6A | `b23aa4449f5f1d56b3eca8a7c0b4c95342b0a63f` | [#165](https://github.com/abilgaiyan/PulseStackAI/actions/runs/49776217695) |

All recorded feature runs completed successfully. The exact-package probe retains its F04 integrated execution and hash-verified, separate-process authoring/execution proof, and additionally exercises public preparation without model requests and explicit invocation with provenance and retry accounting.

Current consumer guidance belongs to the [declarative application guide](../../guides/declarative-application.md), [developer testing guide](../../guides/developer-testing.md) and [application preparation, operation and invocation architecture](../../architecture/application-operation.md). Final cumulative review, PR integration and main CI remain outstanding; this evidence is not a main integration or public release claim.
