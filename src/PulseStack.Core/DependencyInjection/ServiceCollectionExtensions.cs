using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Chat;
using PulseStack.Abstractions.Memory;
using PulseStack.Abstractions.Persistence.AIAssets.Mapping;
using PulseStack.Abstractions.Persistence.AIAssets.Validation;
using PulseStack.Abstractions.Persistence.Mapping;
using PulseStack.Abstractions.Persistence.Serialization;
using PulseStack.Abstractions.Persistence.Validation;
using PulseStack.Abstractions.Providers;
using PulseStack.Abstractions.Runtime.Realization.Binding;
using PulseStack.Abstractions.Runtime.Realization.Composition;
using PulseStack.Abstractions.Runtime.Realization.Evaluation;
using PulseStack.Abstractions.Runtime.Realization.Resolution;
using PulseStack.Abstractions.Runtime.Realization.Validation;
using PulseStack.Abstractions.Security;
using PulseStack.Abstractions.Tools;
using PulseStack.Core.Assets;
using PulseStack.Core.Chat;
using PulseStack.Core.Memory;
using PulseStack.Core.Persistence.AIAssets.Mapping;
using PulseStack.Core.Persistence.AIAssets.Validation;
using PulseStack.Core.Persistence.Mapping;
using PulseStack.Core.Persistence.Serialization;
using PulseStack.Core.Persistence.Validation;
using PulseStack.Core.Resilience;
using PulseStack.Core.Runtime.Realization;
using PulseStack.Core.Runtime.Realization.Binding;
using PulseStack.Core.Runtime.Realization.Composition;
using PulseStack.Core.Runtime.Realization.Evaluation;
using PulseStack.Core.Runtime.Realization.Resolution;
using PulseStack.Core.Runtime.Realization.Validation;
using PulseStack.Core.Security;
using PulseStack.Core.Tools;

namespace PulseStack.Core.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPulseStack(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IToolAuthorizationService, AllowAllToolAuthorizationService>();
        services.TryAddScoped<IToolExecutor, ToolExecutor>();
        services.AddScoped<IConversationMemory, ConversationMemory>();
        services.TryAddSingleton<IConversationMemoryFactory, ConversationMemoryFactory>();
        services.AddHttpClient();
        services.AddPulseStackResilience();

        services.AddSingleton<IToolRegistry>(sp =>
        {
            var registry = new ToolRegistry();
            var tools = sp.GetServices<ITool>();
            foreach (var tool in tools)
            {
                registry.Register(tool);
            }
            return registry;
        });

        services.AddPulseStackModelCatalog();
        services.TryAddSingleton<ModelAssetFactory>();
        services.TryAddSingleton<PromptAssetFactory>();
        services.TryAddSingleton<ToolAssetFactory>();
        services.TryAddSingleton<KnowledgeAssetFactory>();
        services.TryAddSingleton<MemoryAssetFactory>();
        services.TryAddSingleton<PolicyAssetFactory>();
        services.TryAddSingleton<WorkflowAssetFactory>();
        services.TryAddSingleton<ProjectAssetFactory>();
        services.TryAddSingleton<LibraryAssetFactory>();
        services.TryAddSingleton<PackageAssetFactory>();
        services.TryAddSingleton<IChatClientFactoryRegistry>(sp =>
            new ChatClientFactoryRegistry(
                sp.GetServices<ChatClientFactoryRegistration>()));
        services.TryAddSingleton<IProviderResolver, Providers.ProviderResolver>();
        services.TryAddSingleton<ModelRealizer>();
        services.TryAddSingleton<PromptRealizer>();
        services.TryAddSingleton<IToolBindingResolver, ToolBindingResolver>();
        services.TryAddSingleton<IKnowledgeBindingResolver, KnowledgeBindingResolver>();
        services.TryAddSingleton<IMemoryBindingResolver, MemoryBindingResolver>();
        services.TryAddSingleton<IPolicyBindingResolver, PolicyBindingResolver>();
        services.TryAddSingleton<ConditionBindingCatalog>();
        services.TryAddSingleton<IConditionBindingCatalog>(sp =>
            sp.GetRequiredService<ConditionBindingCatalog>());
        services.TryAddSingleton<IConditionBindingResolver>(sp =>
            new ConditionBindingResolver(
                sp.GetRequiredService<ConditionBindingCatalog>(),
                sp.GetRequiredService<IWorkflowValueEvaluator>()));
        services.TryAddSingleton<IWorkflowValueEvaluator, WorkflowValueEvaluator>();
        services.TryAddScoped<IWorkflowComposer, WorkflowComposer>();

        services.TryAddSingleton<IWorkflowMapper, WorkflowMapper>();
        services.TryAddSingleton<IWorkflowSerializer, JsonWorkflowSerializer>();
        services.TryAddSingleton<IWorkflowDeserializer, JsonWorkflowDeserializer>();
        services.TryAddSingleton<IWorkflowValidator, WorkflowValidator>();
        services.TryAddSingleton<IAIAssetDocumentValidator, AIAssetDocumentValidator>();
        services.TryAddSingleton<IAIAssetDocumentMapper, AIAssetDocumentMapper>();

        services.TryAddScoped<InMemoryAssetResolver>(sp =>
            new InMemoryAssetResolver(sp.GetServices<IAsset>()));
        services.TryAddScoped<IAssetResolver>(sp =>
            sp.GetRequiredService<InMemoryAssetResolver>());
        services.TryAddScoped<IAssetDefinitionCatalog>(sp =>
            sp.GetRequiredService<InMemoryAssetResolver>());
        services.TryAddScoped<IAgentGraphValidator, AgentGraphValidator>();
        services.TryAddScoped<IWorkflowGraphValidator, WorkflowGraphValidator>();

        return services;
    }
}
