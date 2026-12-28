using PulseStack.Abstractions.Knowledge;
using PulseStack.Core.Tools;
using PulseStack.Abstractions.Runtime.Realization.Binding;
using PulseStack.Abstractions.Assets;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Persistence.AIAssets.Storage;
using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Agents.DependencyInjection;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;

namespace PulseStack.Agents.Applications;

public static class PulseStackAppServiceCollectionExtensions
{
    private const long MaximumRepresentationSizeBytes = 1024 * 1024;

    /// <summary>
    /// Declares a small application in code and registers <see cref="IPulseStackApp"/> to run it.
    /// </summary>
    /// <remarks>
    /// This composes the PulseStack core, agent and workflow services, and in-memory asset
    /// storage (or file storage with <c>PersistTo</c>), so you do not call
    /// <c>AddPulseStack</c>, <c>AddPulseStackAgents</c> or the storage methods yourself.
    /// Register your model provider separately, for example <c>UseOpenRouter(...)</c>.
    /// One application can be declared per service collection.
    /// </remarks>
    /// <example>
    /// <code>
    /// services.UseOpenRouter(apiKey, "deepseek/deepseek-chat-v3-0324");
    /// services.AddPulseStackApp("Analysis", app => app
    ///     .Agent("Analyst", a => a
    ///         .Model("OpenRouter", "deepseek/deepseek-chat-v3-0324")
    ///         .Instructions("Analyze the supplied text and answer concisely."))
    ///     .Run("Analyst"));
    ///
    /// var result = await provider.GetRequiredService&lt;IPulseStackApp&gt;().RunAsync("text to analyze");
    /// </code>
    /// </example>
    public static IServiceCollection AddPulseStackApp(
        this IServiceCollection services,
        string name,
        Action<PulseStackAppBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        if (services.Any(d => d.ServiceType == typeof(IPulseStackApp)))
        {
            throw new InvalidOperationException(
                "A PulseStack application has already been declared in this service collection. " +
                "Only one application can be declared per service collection.");
        }

        var builder = new PulseStackAppBuilder(name);
        configure(builder);
        var definition = builder.Build();

        if (!services.Any(d => d.ServiceType == typeof(ModelAssetFactory)))
            services.AddPulseStack();

        services.AddPulseStackAgents();

        if (!services.Any(d => d.ServiceType == typeof(IWorkflowRuntime)))
            services.AddPulseStackWorkflows();

        var externalTools = definition.Agents
            .SelectMany(a => a.ExternalTools)
            .DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var configureServices in definition.ServiceConfigurations)
            configureServices(services, externalTools);

        RegisterTools(services, definition);
        RegisterKnowledge(services, definition);

        // Respect storage the application already composed; otherwise compose it.
        if (!services.Any(d => d.ServiceType == typeof(ISerializedAIAssetStore)))
        {
            var storageOptions = new AIAssetStorageOptions
            {
                MaximumRepresentationSizeBytes = MaximumRepresentationSizeBytes
            };

            if (definition.PersistPath is { } path)
            {
                services
                    .AddFileAIAssetStorage(Path.Combine(path, "assets"), storageOptions)
                    .AddFileAIAssetCatalog(Path.Combine(path, "catalog"));
            }
            else
            {
                services
                    .AddInMemoryAIAssetStorage(storageOptions)
                    .AddInMemoryAIAssetCatalog();
            }

            services.AddAIAssetGraphLoading();
        }

        services.AddSingleton<IPulseStackApp>(provider =>
            new PulseStackApp(provider.GetRequiredService<IServiceScopeFactory>(), definition));

        return services;
    }

    private static void RegisterKnowledge(IServiceCollection services, PulseStackAppDefinition definition)
    {
        foreach (var knowledge in definition.KnowledgeSources)
        {
            // The runtime finds a source by its name, so the declared name is the one the source reports.
            services.AddSingleton<IKnowledgeSource>(provider =>
                new DeclaredKnowledgeSource(knowledge.Name, knowledge.Create(provider)));

            var id = new AssetId(PulseStackIds.Create(definition.Name, "knowledge", knowledge.Name));
            services.AddSingleton(new KnowledgeBindingRegistration(KnowledgeAssetFactory.ReferenceFor(id), knowledge.Name));
        }
    }

    private static void RegisterTools(IServiceCollection services, PulseStackAppDefinition definition)
    {
        foreach (var toolType in definition.Agents.SelectMany(a => a.ToolTypes).Distinct())
        {
            // A class the application already registered with AddPulseStackTools is used as it is.
            if (!services.Any(d => d.ServiceType == toolType))
                services.AddPulseStackTools(toolType);

            foreach (var tool in ToolServiceCollectionExtensions.DescribeTools(toolType))
            {
                var id = new AssetId(PulseStackIds.Create(definition.Name, "tool", tool.Name));
                services.AddSingleton(new ToolBindingRegistration(ToolAssetFactory.ReferenceFor(id), tool.Name));
            }
        }

        foreach (var external in definition.Agents.SelectMany(a => a.ExternalTools).DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            var id = new AssetId(PulseStackIds.Create(definition.Name, "tool", external.Name));
            services.AddSingleton(new ToolBindingRegistration(ToolAssetFactory.ReferenceFor(id), external.Name));
        }
    }
}

internal sealed class DeclaredKnowledgeSource(string name, IKnowledgeSource inner) : IKnowledgeSource
{
    public string Name { get; } = name;

    public Task<KnowledgeResult> RetrieveAsync(KnowledgeQuery query, CancellationToken cancellationToken = default)
        => inner.RetrieveAsync(query, cancellationToken);
}
