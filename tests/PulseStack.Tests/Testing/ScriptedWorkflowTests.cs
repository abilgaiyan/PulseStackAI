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
