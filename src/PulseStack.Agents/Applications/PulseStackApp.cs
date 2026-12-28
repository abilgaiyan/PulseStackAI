using PulseStack.Core.Tools;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.Catalog;
using PulseStack.Abstractions.Persistence.AIAssets.Mapping;
using PulseStack.Abstractions.Persistence.AIAssets.Storage;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Workflows;
using PulseStack.Abstractions.Workflows.Values;
using PulseStack.Agents.Builders;
using PulseStack.Core.Assets;

namespace PulseStack.Agents.Applications;

/// <summary>A small application declared with <c>AddPulseStackApp</c>.</summary>
public interface IPulseStackApp
{
    /// <summary>
    /// Stores and publishes the declared definitions. Called automatically by
    /// <see cref="RunAsync"/>; call it at startup to fail fast on configuration errors.
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs the application once with the given input.</summary>
    Task<PulseStackAppResult> RunAsync(string input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the application once and reports progress as it happens: a started event, a started
    /// and completed event per step (nested steps name their parent), and a final
    /// <see cref="WorkflowCompletedProgress"/> whose <c>Result</c> carries the output, usage and cost.
    /// </summary>
    /// <remarks>
    /// A step that fails is reported through events (<c>StepCompletedProgress</c> with
    /// <c>Result.Success == false</c> and the final result's <c>Success == false</c>), not an exception.
    /// An exception is thrown only when the application cannot be prepared (an
    /// <see cref="InvalidOperationException"/> that names the application), when another run of it is
    /// already active, or on cancellation. Stopping enumeration early cancels the run. A consumer that
    /// reads slowly slows the run down.
    /// </remarks>
    IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(string input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="StreamAsync(string, CancellationToken)"/>, with <paramref name="options"/>. Set
    /// <see cref="WorkflowStreamOptions.IncludeTextDeltas"/> to also receive the model's text as it is
    /// generated (<see cref="TextDeltaProgress"/>); agents then call providers in streaming mode.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        string input,
        WorkflowStreamOptions options,
        CancellationToken cancellationToken = default);
}

/// <summary>The outcome of one <see cref="IPulseStackApp.RunAsync"/> call.</summary>
/// <param name="Success">True when every step succeeded.</param>
/// <param name="Output">The final output text. Empty when the run failed.</param>
/// <param name="Error">A description of what failed, or null.</param>
/// <param name="Operation">The full underlying result, for step-level detail.</param>
public sealed record PulseStackAppResult(
    bool Success,
    string Output,
    string? Error,
    AIUsage? Usage,
    AICost? Cost,
    TimeSpan? Duration,
    ApplicationOperationResult Operation);

internal sealed class PulseStackApp : IPulseStackApp
{
    private readonly IServiceScopeFactory _scopes;
    private readonly PulseStackAppDefinition _definition;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private AssetDefinitionKey? _projectKey;

    public PulseStackApp(IServiceScopeFactory scopes, PulseStackAppDefinition definition)
    {
        _scopes = scopes;
        _definition = definition;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_projectKey is not null)
            return;

        await _initializeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // A failed attempt is not cached, so a later call can try again.
            _projectKey ??= await SeedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public async Task<PulseStackAppResult> RunAsync(string input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var scope = _scopes.CreateAsyncScope();
        var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>();

        var outcome = await operation
            .ExecuteAsync(_projectKey!.Value, new ApplicationInvocationRequest(input), cancellationToken)
            .ConfigureAwait(false);

        return outcome switch
        {
            ApplicationOperationResult.InvocationOutcome invocation => new PulseStackAppResult(
                invocation.Result.Success,
                invocation.Result.Success ? invocation.Result.FinalOutput : string.Empty,
                invocation.Result.Success ? null : DescribeFailure(invocation.Result),
                invocation.Result.Usage,
                invocation.Result.Cost,
                invocation.Result.Duration,
                outcome),
            ApplicationOperationResult.LoadOutcome load => Failed(
                $"The application '{_definition.Name}' could not be loaded: {load.Result}", outcome),
            ApplicationOperationResult.RealizationOutcome realization => Failed(
                $"The application '{_definition.Name}' could not be prepared: {realization.Result}", outcome),
            _ => Failed($"Unexpected application outcome '{outcome.GetType().Name}'.", outcome)
        };
    }

    public IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        string input,
        CancellationToken cancellationToken = default)
        => StreamAsync(input, new WorkflowStreamOptions(), cancellationToken);

    public async IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        string input,
        WorkflowStreamOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var scope = _scopes.CreateAsyncScope();
        var operation = scope.ServiceProvider.GetRequiredService<IApplicationOperation>() as IStreamingApplicationOperation
            ?? throw new NotSupportedException("The configured application operation does not support streaming.");

        await using var enumerator = operation
            .StreamAsync(_projectKey!.Value, new ApplicationInvocationRequest(input), options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
            }
            catch (ApplicationOperationException exception)
            {
                throw new InvalidOperationException(
                    $"The application '{_definition.Name}' could not be run: {exception.Message}", exception);
            }

            if (!hasNext)
                yield break;

            yield return enumerator.Current;
        }
    }

    private static PulseStackAppResult Failed(string error, ApplicationOperationResult operation)
        => new(false, string.Empty, error, null, null, null, operation);

    private static string DescribeFailure(ApplicationInvocationResult result)
    {
        var failures = result.Steps
            .SelectMany(step => step.Failures)
            .Select(failure => $"{failure.StepName}: {failure.Code} - {failure.Message}")
            .ToArray();

        return failures.Length == 0
            ? "The application run did not succeed."
            : string.Join(Environment.NewLine, failures);
    }

    private async Task<AssetDefinitionKey> SeedAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;

        var (project, definitions) = BuildAssets(services);

        var mapper = services.GetRequiredService<IAIAssetDocumentMapper>();
        var writer = services.GetRequiredService<IAIAssetWriter>();
        var publisher = services.GetRequiredService<IAIAssetPublisher>();

        foreach (var definition in definitions)
        {
            var key = AssetDefinitionKey.From(definition);
            var result = await writer
                .WriteAsync(key, mapper.ToDocument(definition), cancellationToken)
                .ConfigureAwait(false);

            if (result == AIAssetWriteResult.Conflict)
            {
                throw new InvalidOperationException(
                    $"The stored {definition.Type} definition {key.Id} for application '{_definition.Name}' differs " +
                    "from the one declared in code. Stored definitions are versioned 1.0.0 and cannot be changed in " +
                    "place. Use a new PersistTo(...) path, delete the old one, or use the default in-memory storage.");
            }
        }

        foreach (var definition in definitions)
        {
            var key = AssetDefinitionKey.From(definition);
            var result = await publisher.PublishAsync(key, cancellationToken).ConfigureAwait(false);

            if (result is not (AIAssetPublicationResult.Published or AIAssetPublicationResult.AlreadyPublished))
            {
                throw new InvalidOperationException(
                    $"Could not publish the {definition.Type} definition {key.Id} for application '{_definition.Name}': {result}.");
            }
        }

        return AssetDefinitionKey.From(project);
    }

    private (IAsset Project, IReadOnlyList<IAsset> All) BuildAssets(IServiceProvider services)
    {
        var models = services.GetRequiredService<ModelAssetFactory>();
        var prompts = services.GetRequiredService<PromptAssetFactory>();
        var workflows = services.GetRequiredService<WorkflowAssetFactory>();
        var projects = services.GetRequiredService<ProjectAssetFactory>();
        var toolFactory = services.GetRequiredService<ToolAssetFactory>();
        var knowledgeFactory = services.GetRequiredService<KnowledgeAssetFactory>();

        var app = _definition.Name;
        var all = new List<IAsset>();
        var agents = new Dictionary<string, AgentDefinition>(StringComparer.OrdinalIgnoreCase);
        var sharedModels = new Dictionary<string, ModelAsset>(StringComparer.OrdinalIgnoreCase);
        var toolAssets = new Dictionary<string, ToolAsset>(StringComparer.OrdinalIgnoreCase);

        var knowledgeAssets = new Dictionary<string, KnowledgeAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in _definition.KnowledgeSources)
        {
            var knowledgeAsset = knowledgeFactory.Create(
                new AssetId(PulseStackIds.Create(app, "knowledge", source.Name)),
                new KnowledgeAssetOptions
                {
                    Name = source.Name,
                    Description = $"Knowledge '{source.Name}' of application '{app}'."
                });
            knowledgeAssets.Add(source.Name, knowledgeAsset);
            all.Add(knowledgeAsset);
        }

        foreach (var spec in _definition.Agents)
        {
            // A model's identity is its provider and model, so agents that use the same model
            // share one Model asset instead of declaring duplicates.
            var modelKey = $"{spec.Provider}/{spec.Model}";
            if (!sharedModels.TryGetValue(modelKey, out var model))
            {
                model = models.Create(
                    new AssetId(PulseStackIds.Create(app, "model", spec.Provider, spec.Model)),
                    new ModelAssetOptions(spec.Provider, spec.Model));
                sharedModels.Add(modelKey, model);
                all.Add(model);
            }

            var prompt = prompts.Create(
                new AssetId(PulseStackIds.Create(app, "prompt", spec.Name)),
                new PromptAssetOptions
                {
                    Name = $"{spec.Name} Prompt",
                    SystemInstructions = spec.Instructions
                });

            var agentBuilder = new AgentBuilder(spec.Name)
                .WithId(new AssetId(spec.Id ?? PulseStackIds.Create(app, "agent", spec.Name)))
                .WithGoal(spec.Goal)
                .WithRole(spec.Role)
                .UseModel(Reference(model))
                .UsePrompt(Reference(prompt));

            // Tools are shared by name, like models: one Tool asset however many agents use it.
            foreach (var tool in spec.ToolTypes.SelectMany(ToolServiceCollectionExtensions.DescribeTools).Concat(spec.ExternalTools))
            {
                if (!toolAssets.TryGetValue(tool.Name, out var toolAsset))
                {
                    toolAsset = toolFactory.Create(
                        new AssetId(PulseStackIds.Create(app, "tool", tool.Name)),
                        new ToolAssetOptions
                        {
                            Name = tool.Name,
                            Description = tool.Description,
                            Category = tool.Category
                        });
                    toolAssets.Add(tool.Name, toolAsset);
                    all.Add(toolAsset);
                }

                agentBuilder.UseTool(Reference(toolAsset));
            }

            foreach (var knowledgeName in spec.KnowledgeNames)
                agentBuilder.UseKnowledge(Reference(knowledgeAssets[knowledgeName]));

            var agent = agentBuilder.Build();

            all.Add(prompt);
            all.Add(agent);
            agents.Add(spec.Name, agent);
        }

        var steps = new List<IdentityCompleteWorkflowStep>();
        for (var index = 0; index < _definition.Steps.Count; index++)
        {
            var step = _definition.Steps[index];
            var runs = step.Agents
                .Select((agentName, child) => DurableWorkflowStep.Run(
                    new WorkflowStepId(PulseStackIds.Create(app, "step", index.ToString(), child.ToString())),
                    Reference(agents[agentName])))
                .ToArray();

            if (step.Condition is not null)
            {
                steps.Add(DurableWorkflowStep.Conditional(
                    new WorkflowStepId(PulseStackIds.Create(app, "step", index.ToString())),
                    $"Condition {index + 1}",
                    step.Condition.ToDefinition(),
                    runs[0],
                    runs.Length > 1 ? runs[1] : null));
                continue;
            }

            if (step.ForEachLine)
            {
                steps.Add(DurableWorkflowStep.Loop(
                    new WorkflowStepId(PulseStackIds.Create(app, "step", index.ToString())),
                    new CurrentOutputValueDefinition(),
                    runs[0],
                    $"ForEach {index + 1}",
                    fanOutText: true));
                continue;
            }

            if (step.MaxAttempts > 1)
            {
                steps.Add(DurableWorkflowStep.Retry(
                    new WorkflowStepId(PulseStackIds.Create(app, "step", index.ToString(), "retry")),
                    runs[0],
                    step.MaxAttempts,
                    $"Retry {index + 1}"));
                continue;
            }

            steps.Add(step.Name is null
                ? runs[0]
                : DurableWorkflowStep.Parallel(
                    new WorkflowStepId(PulseStackIds.Create(app, "step", index.ToString())),
                    step.Name,
                    runs));
        }

        var workflow = workflows.Create(
            new AssetId(PulseStackIds.Create(app, "workflow")),
            new IdentityCompleteWorkflowAssetOptions
            {
                Name = $"{app} Workflow",
                Description = $"Workflow of the '{app}' application.",
                Steps = steps
            });
        all.Add(workflow);

        var project = projects.Create(
            new AssetId(_definition.ProjectId ?? PulseStackIds.Create(app, "project")),
            new ProjectAssetOptions
            {
                Name = app,
                Description = $"Application '{app}' declared in code.",
                EntryWorkflow = Reference(workflow),
                OwnedAssets = all.Select(Reference).ToArray()
            });
        all.Add(project);

        return (project, all);
    }

    private static AssetReference Reference(IAsset asset)
        => new(asset.Type, asset.Id, asset.Urn, asset.Version);
}
