using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.Catalog;
using PulseStack.Abstractions.Persistence.AIAssets.Mapping;
using PulseStack.Abstractions.Persistence.AIAssets.Storage;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Definitions;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Testing;

public sealed class ScriptedWorkflowTests
{
    [Fact]
    public async Task Persisted_sequential_workflow_executes_offline_after_provider_restart()
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-scripted-");
        try
        {
            AssetDefinitionKey projectKey;
            AssetDefinitionKey workflowKey;

            // The authoring provider cannot realize a model client.
            await using (var authoring = BuildProvider(directory.FullName,
                () => throw new InvalidOperationException("Authoring must not realize a model.")))
            {
                var model = authoring.GetRequiredService<ModelAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000001"),
                    new ModelAssetOptions("Scripted", "offline"));

                var agentFactory = new AgentDefinitionFactory();
                var inspector = agentFactory.Create(
                    Id("10000000-0000-0000-0000-000000000002"),
                    new AgentDefinitionOptions
                    {
                        Name = "Inspector",
                        Goal = "Inspect the supplied machine status.",
                        Role = "Inspector",
                        Model = Reference(model)
                    });
                var reviewer = agentFactory.Create(
                    Id("10000000-0000-0000-0000-000000000003"),
                    new AgentDefinitionOptions
                    {
                        Name = "Reviewer",
                        Goal = "Review the inspection result.",
                        Role = "Reviewer",
                        Model = Reference(model)
                    });
                var workflow = authoring.GetRequiredService<WorkflowAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000004"),
                    new IdentityCompleteWorkflowAssetOptions
                    {
                        Name = "Inspection workflow",
                        Steps =
                        [
                            DurableWorkflowStep.Run(
                                new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001")),
                                Reference(inspector)),
                            DurableWorkflowStep.Run(
                                new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000002")),
                                Reference(reviewer))
                        ]
                    });
                var project = authoring.GetRequiredService<ProjectAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000005"),
                    new ProjectAssetOptions
                    {
                        Name = "Inspection application",
                        EntryWorkflow = Reference(workflow),
                        OwnedAssets = [Reference(model), Reference(inspector), Reference(reviewer), Reference(workflow)]
                    });

                await PersistAndPublishAsync(authoring, [model, inspector, reviewer, workflow, project]);
                projectKey = AssetDefinitionKey.From(project);
                workflowKey = AssetDefinitionKey.From(workflow);
            }

            // Recompose from disk using only the saved definition key and an offline model factory.
            var responses = new Queue<ChatResponse>(
                [Response("inspection complete", 5, 2), Response("review approved", 8, 3)]);
            var clients = new List<ScriptedChatClient>();
            await using var execution = BuildProvider(directory.FullName, () =>
            {
                var response = responses.Dequeue();
                var client = ScriptedChatClient.FromResponses([() => response]);
                clients.Add(client);
                return client;
            });
            await using var scope = execution.CreateAsyncScope();

            var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>();
            var outcome = await operation.ExecuteAsync(projectKey, new ApplicationInvocationRequest("inspect press"));

            var invocation = Assert.IsType<ApplicationOperationResult.InvocationOutcome>(outcome).Result;
            Assert.True(invocation.Success);
            Assert.Equal(projectKey, AssetDefinitionKey.From(invocation.Project));
            Assert.Equal(workflowKey, AssetDefinitionKey.From(invocation.EntryWorkflow));
            Assert.Equal("review approved", invocation.FinalOutput);
            Assert.Collection(invocation.Steps,
                step =>
                {
                    Assert.True(step.Success);
                    Assert.Equal("Inspector", step.StepName);
                    Assert.Equal("inspection complete", step.Output);
                    Assert.Equal(7L, Assert.IsType<AIUsage>(step.Usage).TotalTokens);
                },
                step =>
                {
                    Assert.True(step.Success);
                    Assert.Equal("Reviewer", step.StepName);
                    Assert.Equal("review approved", step.Output);
                    Assert.Equal(11L, Assert.IsType<AIUsage>(step.Usage).TotalTokens);
                });

            var usage = Assert.IsType<AIUsage>(invocation.Usage);
            Assert.Equal("Scripted", usage.Provider);
            Assert.Equal("offline", usage.Model);
            Assert.Equal(13L, usage.PromptTokens);
            Assert.Equal(5L, usage.CompletionTokens);
            Assert.Equal(18L, usage.TotalTokens);
            Assert.False(usage.IsPartial);
            Assert.Null(invocation.Cost);

            Assert.Empty(responses);
            Assert.Collection(clients,
                client => Assert.Equal("inspect press", Assert.Single(client.Requests).Messages.Last()),
                client => Assert.Equal("inspection complete", Assert.Single(client.Requests).Messages.Last()));
            Assert.All(clients, client => Assert.Equal(0, client.RemainingResponses));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Persisted_retry_step_observes_attempt_limit_and_terminal_outcome(int failuresBeforeSuccess)
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-scripted-retry-");
        try
        {
            const int maxAttempts = 2;
            const string input = "inspect press";
            var runId = new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001"));
            var retryId = new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000002"));

            var script = new List<Func<ChatResponse>>();
            for (var i = 0; i < failuresBeforeSuccess; i++)
                script.Add(() => throw new TimeoutException("scripted transient failure"));
            script.Add(() => Response("inspection recovered", 5, 2));
            script.Add(() => throw new InvalidOperationException("Unexpected attempt after success."));

            var clients = new List<ScriptedChatClient>();
            await using var provider = BuildProvider(directory.FullName, () =>
            {
                var client = ScriptedChatClient.FromResponses(script);
                clients.Add(client);
                return client;
            });
            var model = provider.GetRequiredService<ModelAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000001"),
                new ModelAssetOptions("Scripted", "offline"));
            var agent = new AgentDefinitionFactory().Create(
                Id("10000000-0000-0000-0000-000000000002"),
                new AgentDefinitionOptions
                {
                    Name = "Inspector",
                    Goal = "Inspect the supplied machine status.",
                    Role = "Inspector",
                    Model = Reference(model)
                });
            var workflow = provider.GetRequiredService<WorkflowAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000003"),
                new IdentityCompleteWorkflowAssetOptions
                {
                    Name = "Retry workflow",
                    Steps =
                    [
                        DurableWorkflowStep.Retry(retryId,
                            DurableWorkflowStep.Run(runId, Reference(agent)),
                            maxAttempts: maxAttempts, name: "Retry inspection")
                    ]
                });
            var project = provider.GetRequiredService<ProjectAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000004"),
                new ProjectAssetOptions
                {
                    Name = "Retry application",
                    EntryWorkflow = Reference(workflow),
                    OwnedAssets = [Reference(model), Reference(agent), Reference(workflow)]
                });
            await PersistAndPublishAsync(provider, [model, agent, workflow, project]);
            Assert.Empty(clients);

            await using var scope = provider.CreateAsyncScope();
            var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>();
            var outcome = await operation.ExecuteAsync(
                AssetDefinitionKey.From(project), new ApplicationInvocationRequest(input));

            var invocation = Assert.IsType<ApplicationOperationResult.InvocationOutcome>(outcome).Result;
            var step = Assert.Single(invocation.Steps);
            var client = Assert.Single(clients);
            var expectedSuccess = failuresBeforeSuccess < maxAttempts;
            var expectedAttempts = Math.Min(failuresBeforeSuccess + 1, maxAttempts);

            Assert.Equal(expectedSuccess, invocation.Success);
            Assert.Equal(expectedSuccess, step.Success);
            Assert.Equal("Retry inspection", step.StepName);
            Assert.False(step.IsSkipped);
            Assert.Equal(expectedAttempts, client.Requests.Count);
            Assert.All(client.Requests, request => Assert.Equal(input, request.Messages.Last()));
            Assert.Equal(script.Count - expectedAttempts, client.RemainingResponses);
            Assert.Null(step.Cost);
            Assert.Null(invocation.Cost);

            if (expectedSuccess)
            {
                Assert.Equal("inspection recovered", invocation.FinalOutput);
                Assert.Equal("inspection recovered", step.Output);
                Assert.Empty(step.Failures);
                var usage = Assert.IsType<AIUsage>(step.Usage);
                Assert.Equal("Scripted", usage.Provider);
                Assert.Equal(5L, usage.PromptTokens);
                Assert.Equal(2L, usage.CompletionTokens);
                Assert.Equal(7L, usage.TotalTokens);
                Assert.Equal(failuresBeforeSuccess > 0, usage.IsPartial);
                var applicationUsage = Assert.IsType<AIUsage>(invocation.Usage);
                Assert.Equal(usage.TotalTokens, applicationUsage.TotalTokens);
                Assert.Equal(usage.IsPartial, applicationUsage.IsPartial);
            }
            else
            {
                Assert.Equal(input, invocation.FinalOutput);
                Assert.Equal(input, step.Output);
                Assert.Null(step.Usage);
                Assert.Null(invocation.Usage);
                var failure = Assert.Single(step.Failures);
                Assert.Equal(runId, failure.StepId);
                Assert.Equal("Inspector", failure.StepName);
                Assert.Equal("AgentExecutionFailed", failure.Code);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Persisted_application_can_be_invoked_again_after_failure_or_cancellation(bool cancel)
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-scripted-outcome-");
        try
        {
            using var source = new CancellationTokenSource();
            var clients = new List<ScriptedChatClient>();
            const string input = "inspect press";
            var runId = new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001"));
            var retryId = new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000002"));

            ChatResponse FailOrCancel()
            {
                if (cancel)
                {
                    source.Cancel();
                    source.Token.ThrowIfCancellationRequested();
                }

                throw new TimeoutException("scripted transient failure");
            }

            await using var provider = BuildProvider(directory.FullName, () =>
            {
                var client = clients.Count == 0
                    ? ScriptedChatClient.FromResponses([
                        FailOrCancel, FailOrCancel, () => Response("unexpected extra attempt", 1, 1)])
                    : ScriptedChatClient.FromResponses([() => Response("inspection complete", 5, 2)]);
                clients.Add(client);
                return client;
            });
            var model = provider.GetRequiredService<ModelAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000001"),
                new ModelAssetOptions("Scripted", "offline"));
            var agent = new AgentDefinitionFactory().Create(
                Id("10000000-0000-0000-0000-000000000002"),
                new AgentDefinitionOptions
                {
                    Name = "Inspector",
                    Goal = "Inspect the supplied machine status.",
                    Role = "Inspector",
                    Model = Reference(model)
                });
            var workflow = provider.GetRequiredService<WorkflowAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000003"),
                new IdentityCompleteWorkflowAssetOptions
                {
                    Name = "Retry workflow",
                    Steps =
                    [
                        DurableWorkflowStep.Retry(retryId,
                            DurableWorkflowStep.Run(runId, Reference(agent)), maxAttempts: 2)
                    ]
                });
            var project = provider.GetRequiredService<ProjectAssetFactory>().Create(
                Id("10000000-0000-0000-0000-000000000004"),
                new ProjectAssetOptions
                {
                    Name = "Retry application",
                    EntryWorkflow = Reference(workflow),
                    OwnedAssets = [Reference(model), Reference(agent), Reference(workflow)]
                });
            await PersistAndPublishAsync(provider, [model, agent, workflow, project]);
            var projectKey = AssetDefinitionKey.From(project);
            var workflowKey = AssetDefinitionKey.From(workflow);
            Assert.Empty(clients);

            await using var scope = provider.CreateAsyncScope();
            var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>();
            if (cancel)
            {
                var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => operation.ExecuteAsync(projectKey, new ApplicationInvocationRequest(input), source.Token));

                Assert.True(source.IsCancellationRequested);
                Assert.Equal(source.Token, cancellation.CancellationToken);
            }
            else
            {
                var outcome = await operation.ExecuteAsync(projectKey, new ApplicationInvocationRequest(input), source.Token);
                var invocation = Assert.IsType<ApplicationOperationResult.InvocationOutcome>(outcome).Result;
                Assert.False(invocation.Success);
                Assert.Equal(projectKey, AssetDefinitionKey.From(invocation.Project));
                Assert.Equal(workflowKey, AssetDefinitionKey.From(invocation.EntryWorkflow));
                Assert.Equal(input, invocation.FinalOutput);
                var step = Assert.Single(invocation.Steps);
                Assert.False(step.Success);
                Assert.Equal(runId, Assert.Single(step.Failures).StepId);
                Assert.Null(invocation.Usage);
                Assert.False(source.IsCancellationRequested);
            }

            var firstClient = Assert.Single(clients);
            var expectedAttempts = cancel ? 1 : 2;
            Assert.Equal(expectedAttempts, firstClient.Requests.Count);
            Assert.Equal(3 - expectedAttempts, firstClient.RemainingResponses);

            // Explicitly re-enter the public operation with an uncancelled token.
            // The persisted definitions are not re-authored or published again.
            var recovery = await operation.ExecuteAsync(projectKey, new ApplicationInvocationRequest("inspect again"));
            var result = Assert.IsType<ApplicationOperationResult.InvocationOutcome>(recovery).Result;
            Assert.True(result.Success);
            Assert.Equal(projectKey, AssetDefinitionKey.From(result.Project));
            Assert.Equal(workflowKey, AssetDefinitionKey.From(result.EntryWorkflow));
            Assert.Equal("inspection complete", result.FinalOutput);
            var recoveredStep = Assert.Single(result.Steps);
            Assert.True(recoveredStep.Success);
            Assert.Empty(recoveredStep.Failures);
            var usage = Assert.IsType<AIUsage>(result.Usage);
            Assert.Equal(7L, usage.TotalTokens);
            Assert.False(usage.IsPartial);
            Assert.Equal(2, clients.Count);
            Assert.NotSame(firstClient, clients[1]);
            Assert.Equal("inspect again", Assert.Single(clients[1].Requests).Messages.Last());
            Assert.Equal(0, clients[1].RemainingResponses);
            Assert.Equal(expectedAttempts, firstClient.Requests.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Persisted_application_preparation_is_non_invoking_and_supports_explicit_reuse()
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-prepared-");
        try
        {
            AssetDefinitionKey projectKey;
            await using (var authoring = BuildProvider(directory.FullName,
                () => throw new InvalidOperationException("Authoring must not realize a model.")))
            {
                var model = authoring.GetRequiredService<ModelAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000001"),
                    new ModelAssetOptions("Scripted", "offline"));
                var agent = new AgentDefinitionFactory().Create(
                    Id("10000000-0000-0000-0000-000000000002"),
                    new AgentDefinitionOptions
                    {
                        Name = "Inspector",
                        Goal = "Inspect the supplied machine status.",
                        Role = "Inspector",
                        Model = Reference(model)
                    });
                var workflow = authoring.GetRequiredService<WorkflowAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000003"),
                    new IdentityCompleteWorkflowAssetOptions
                    {
                        Name = "Inspection workflow",
                        Steps =
                        [
                            DurableWorkflowStep.Run(
                                new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001")),
                                Reference(agent))
                        ]
                    });
                var project = authoring.GetRequiredService<ProjectAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000004"),
                    new ProjectAssetOptions
                    {
                        Name = "Inspection application",
                        EntryWorkflow = Reference(workflow),
                        OwnedAssets = [Reference(model), Reference(agent), Reference(workflow)]
                    });
                await PersistAndPublishAsync(authoring, [model, agent, workflow, project]);
                projectKey = AssetDefinitionKey.From(project);
            }

            var clients = new List<ScriptedChatClient>();
            await using var execution = BuildProvider(directory.FullName, () =>
            {
                var client = ScriptedChatClient.FromResponses([
                    () => Response("first inspection", 5, 2),
                    () => Response("second inspection", 8, 3)]);
                clients.Add(client);
                return client;
            });
            await using var scope = execution.CreateAsyncScope();
            var preparer = scope.ServiceProvider.GetRequiredService<IApplicationPreparer>();
            var invoker = scope.ServiceProvider.GetRequiredService<IApplicationInvoker>();

            var first = Assert.IsType<ApplicationPreparationResult.Success>(
                await preparer.PrepareAsync(projectKey)).Application;
            var second = Assert.IsType<ApplicationPreparationResult.Success>(
                await preparer.PrepareAsync(projectKey)).Application;

            Assert.NotSame(first, second);
            Assert.Equal(projectKey, AssetDefinitionKey.From(first.Project));
            Assert.Equal(projectKey, AssetDefinitionKey.From(second.Project));
            Assert.Equal(2, clients.Count);
            Assert.NotSame(clients[0], clients[1]);
            Assert.All(clients, client =>
            {
                Assert.Empty(client.Requests);
                Assert.Equal(2, client.RemainingResponses);
            });

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => invoker.InvokeAsync(first, new ApplicationInvocationRequest("canceled"), canceled.Token));
            Assert.Equal(canceled.Token, cancellation.CancellationToken);
            Assert.Empty(clients[0].Requests);

            var firstResult = await invoker.InvokeAsync(first, new ApplicationInvocationRequest("inspect press"));
            var secondResult = await invoker.InvokeAsync(first, new ApplicationInvocationRequest("inspect lathe"));
            var independentResult = await invoker.InvokeAsync(second, new ApplicationInvocationRequest("inspect mill"));

            Assert.True(firstResult.Success);
            Assert.True(secondResult.Success);
            Assert.True(independentResult.Success);
            Assert.Equal("first inspection", firstResult.FinalOutput);
            Assert.Equal("second inspection", secondResult.FinalOutput);
            Assert.Equal("first inspection", independentResult.FinalOutput);
            Assert.Single(firstResult.Steps);
            Assert.Single(secondResult.Steps);
            Assert.Single(independentResult.Steps);
            Assert.Equal(7L, Assert.IsType<AIUsage>(firstResult.Usage).TotalTokens);
            Assert.Equal(11L, Assert.IsType<AIUsage>(secondResult.Usage).TotalTokens);
            Assert.Equal(7L, Assert.IsType<AIUsage>(independentResult.Usage).TotalTokens);
            Assert.Collection(clients[0].Requests,
                request => Assert.Equal("inspect press", request.Messages.Last()),
                request => Assert.Equal("inspect lathe", request.Messages.Last()));
            Assert.Equal("inspect mill", Assert.Single(clients[1].Requests).Messages.Last());
            Assert.Equal(0, clients[0].RemainingResponses);
            Assert.Equal(1, clients[1].RemainingResponses);
            Assert.Equal(2, clients.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Prepared_application_rejects_overlap_and_recovers_after_inflight_cancellation()
    {
        var directory = Directory.CreateTempSubdirectory("pulsestack-prepared-overlap-");
        try
        {
            AssetDefinitionKey projectKey;
            await using (var authoring = BuildProvider(directory.FullName,
                () => throw new InvalidOperationException("Authoring must not realize a model.")))
            {
                var model = authoring.GetRequiredService<ModelAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000001"),
                    new ModelAssetOptions("Scripted", "offline"));
                var agent = new AgentDefinitionFactory().Create(
                    Id("10000000-0000-0000-0000-000000000002"),
                    new AgentDefinitionOptions
                    {
                        Name = "Inspector",
                        Goal = "Inspect the supplied machine status.",
                        Role = "Inspector",
                        Model = Reference(model)
                    });
                var workflow = authoring.GetRequiredService<WorkflowAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000003"),
                    new IdentityCompleteWorkflowAssetOptions
                    {
                        Name = "Inspection workflow",
                        Steps =
                        [
                            DurableWorkflowStep.Run(
                                new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001")),
                                Reference(agent))
                        ]
                    });
                var project = authoring.GetRequiredService<ProjectAssetFactory>().Create(
                    Id("10000000-0000-0000-0000-000000000004"),
                    new ProjectAssetOptions
                    {
                        Name = "Inspection application",
                        EntryWorkflow = Reference(workflow),
                        OwnedAssets = [Reference(model), Reference(agent), Reference(workflow)]
                    });
                await PersistAndPublishAsync(authoring, [model, agent, workflow, project]);
                projectKey = AssetDefinitionKey.From(project);
            }

            using var cancellation = new CancellationTokenSource();
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim(false);
            var client = ScriptedChatClient.FromResponses([
                () =>
                {
                    entered.SetResult(true);
                    if (!release.Wait(TimeSpan.FromSeconds(15)))
                        throw new TimeoutException("Test did not release the active invocation.");
                    cancellation.Token.ThrowIfCancellationRequested();
                    return Response("unexpected success", 1, 1);
                },
                () => Response("recovered inspection", 5, 2)]);
            await using var execution = BuildProvider(directory.FullName, () => client);
            await using var scope = execution.CreateAsyncScope();
            var preparer = scope.ServiceProvider.GetRequiredService<IApplicationPreparer>();
            var invoker = scope.ServiceProvider.GetRequiredService<IApplicationInvoker>();
            var application = Assert.IsType<ApplicationPreparationResult.Success>(
                await preparer.PrepareAsync(projectKey)).Application;
            Assert.Empty(client.Requests);

            var active = Task.Run(() => invoker.InvokeAsync(application,
                new ApplicationInvocationRequest("active inspection"), cancellation.Token));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var overlap = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => invoker.InvokeAsync(application, new ApplicationInvocationRequest("overlap"))
                        .WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal("The realized application already has an active invocation.", overlap.Message);
                Assert.Single(client.Requests);
                Assert.Equal(1, client.RemainingResponses);
                cancellation.Cancel();
            }
            finally
            {
                release.Set();
                // Drain the active invocation even if an overlap assertion fails.
                try { await active.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            }

            var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
            Assert.Equal(cancellation.Token, canceled.CancellationToken);
            var recovered = await invoker.InvokeAsync(application,
                new ApplicationInvocationRequest("inspect again"));
            Assert.True(recovered.Success);
            Assert.Equal("recovered inspection", recovered.FinalOutput);
            Assert.Equal(7L, Assert.IsType<AIUsage>(recovered.Usage).TotalTokens);
            Assert.Empty(Assert.Single(recovered.Steps).Failures);
            Assert.Collection(client.Requests,
                request => Assert.Equal("active inspection", request.Messages.Last()),
                request => Assert.Equal("inspect again", request.Messages.Last()));
            Assert.Equal(0, client.RemainingResponses);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static ServiceProvider BuildProvider(string root, Func<ScriptedChatClient> createClient)
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.AddPulseStackAgents();
        services.AddPulseStackWorkflows();
        services.AddFileAIAssetStorage(Path.Combine(root, "assets"),
            new AIAssetStorageOptions { MaximumRepresentationSizeBytes = 1024 * 1024 });
        services.AddFileAIAssetCatalog(Path.Combine(root, "catalog"));
        services.AddAIAssetGraphLoading();
        services.UseScriptedModel("offline", createClient);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task PersistAndPublishAsync(IServiceProvider provider, IReadOnlyList<IAsset> assets)
    {
        var mapper = provider.GetRequiredService<IAIAssetDocumentMapper>();
        var writer = provider.GetRequiredService<IAIAssetWriter>();
        var publisher = provider.GetRequiredService<IAIAssetPublisher>();

        foreach (var asset in assets)
            Assert.Equal(AIAssetWriteResult.Created,
                await writer.WriteAsync(AssetDefinitionKey.From(asset), mapper.ToDocument(asset)));

        foreach (var asset in assets)
            Assert.Equal(AIAssetPublicationResult.Published,
                await publisher.PublishAsync(AssetDefinitionKey.From(asset)));
    }

    private static AssetId Id(string value) => new(Guid.Parse(value));

    private static AssetReference Reference(IAsset asset) =>
        new(asset.Type, asset.Id, asset.Urn, asset.Version);

    private static ChatResponse Response(string text, long input, long output) =>
        new(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = input,
                OutputTokenCount = output,
                TotalTokenCount = input + output
            }
        };
}
