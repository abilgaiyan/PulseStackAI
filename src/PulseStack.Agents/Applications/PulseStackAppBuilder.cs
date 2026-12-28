using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Knowledge;
using PulseStack.Core.Tools;
namespace PulseStack.Agents.Applications;

/// <summary>
/// Declares a small application in code: agents, and the steps that run them.
/// </summary>
/// <remarks>
/// Asset identities are derived from names, so the same declaration always produces the same
/// identities. Renaming an agent or the application changes its identity; pin it with
/// <see cref="PulseStackAgentBuilder.WithId"/> or <see cref="WithId"/>.
/// </remarks>
public sealed class PulseStackAppBuilder
{
    private readonly List<PulseStackAgentBuilder> _agents = [];
    private readonly List<PulseStackStepSpec> _steps = [];
    private readonly List<PulseStackKnowledgeSpec> _knowledgeSources = [];
    private readonly List<Action<IServiceCollection, IReadOnlyList<ToolDeclaration>>> _serviceConfigurations = [];
    private readonly Dictionary<string, (string Provider, string Model)> _models = new(StringComparer.OrdinalIgnoreCase);

    internal PulseStackAppBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
    }

    internal string Name { get; }

    internal Guid? ProjectId { get; private set; }

    internal string? PersistPath { get; private set; }

    /// <summary>
    /// Names a provider and model so agents can pick it with <c>Model("name")</c> instead of repeating
    /// the provider and model id. Change it here to move every agent that uses it.
    /// </summary>
    public PulseStackAppBuilder Model(string name, string provider, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        if (!_models.TryAdd(name, (provider, model)))
            throw new InvalidOperationException($"Application '{Name}' declares model '{name}' more than once.");

        return this;
    }

    /// <summary>
    /// Declares a source of reference material that agents can use with <c>agent.Knowledge(name)</c>. The
    /// source is created from the service provider the first time an agent needs it. Packages such as
    /// <c>PulseStack.Knowledge</c> offer ready-made ones.
    /// </summary>
    public PulseStackAppBuilder KnowledgeSource(string name, Func<IServiceProvider, IKnowledgeSource> create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(create);

        if (_knowledgeSources.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Application '{Name}' declares knowledge '{name}' more than once.");

        _knowledgeSources.Add(new PulseStackKnowledgeSpec(name, create));
        return this;
    }

    /// <summary>
    /// Lets a package register the services its declarations need, for example the connection behind
    /// tools from an MCP server. The callbacks run when the application is added to the service collection
    /// and receive every external tool that agents declared with <c>agent.ExternalTool(...)</c>.
    /// </summary>
    public PulseStackAppBuilder ConfigureServices(Action<IServiceCollection, IReadOnlyList<ToolDeclaration>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        _serviceConfigurations.Add(configure);
        return this;
    }

    /// <summary>Declares an agent. Its name is used to refer to it from steps.</summary>
    public PulseStackAppBuilder Agent(string name, Action<PulseStackAgentBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var agent = new PulseStackAgentBuilder(name);
        configure(agent);
        _agents.Add(agent);
        return this;
    }

    /// <summary>Adds a step that runs one agent. Steps run in the order they are added.</summary>
    public PulseStackAppBuilder Run(string agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        _steps.Add(new PulseStackStepSpec(null, [agent]));
        return this;
    }

    /// <summary>
    /// Adds a step that runs one agent and runs it again, up to <paramref name="maxAttempts"/> times in
    /// total, if it fails.
    /// </summary>
    public PulseStackAppBuilder Retry(string agent, int maxAttempts = 3)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        _steps.Add(new PulseStackStepSpec(null, [agent], null, maxAttempts));
        return this;
    }

    /// <summary>
    /// Adds a step that splits the previous output into lines and runs <paramref name="agent"/> once per
    /// line, with that line as its input. The outputs are joined, one per line, and passed on. When the
    /// previous output has no lines the step does nothing.
    /// </summary>
    public PulseStackAppBuilder ForEach(string agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        _steps.Add(new PulseStackStepSpec(null, [agent], null, 1, true));
        return this;
    }

    /// <summary>
    /// Adds a step that runs several agents at the same time. Their outputs are joined,
    /// one per line, and passed to the next step.
    /// </summary>
    public PulseStackAppBuilder Parallel(string name, params string[] agents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(agents);

        _steps.Add(new PulseStackStepSpec(name, agents));
        return this;
    }

    /// <summary>
    /// Adds a step that runs <paramref name="thenAgent"/> when <paramref name="condition"/> holds and
    /// <paramref name="elseAgent"/> (if given) otherwise. Without an else agent the previous output
    /// passes through unchanged when the condition is false.
    /// </summary>
    public PulseStackAppBuilder If(PulseStackCondition condition, string thenAgent, string? elseAgent = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentException.ThrowIfNullOrWhiteSpace(thenAgent);

        _steps.Add(new PulseStackStepSpec(
            null,
            elseAgent is null ? [thenAgent] : [thenAgent, elseAgent],
            condition));
        return this;
    }

    /// <summary>Pins the identity of the application's Project asset.</summary>
    public PulseStackAppBuilder WithId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("The id cannot be empty.", nameof(id));

        ProjectId = id;
        return this;
    }

    /// <summary>
    /// Keeps definitions in files under <paramref name="path"/> instead of in memory.
    /// Stored definitions cannot be changed in place: if you edit an agent or prompt, use a new
    /// path or delete the old one.
    /// </summary>
    public PulseStackAppBuilder PersistTo(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        PersistPath = path;
        return this;
    }

    internal PulseStackAppDefinition Build()
    {
        if (_agents.Count == 0)
            throw new InvalidOperationException($"Application '{Name}' declares no agents. Add one with Agent(...).");

        if (_steps.Count == 0)
            throw new InvalidOperationException($"Application '{Name}' declares no steps. Add one with Run(...).");

        var agents = _agents.Select(a => a.Build(_models)).ToArray();

        var duplicate = agents
            .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Application '{Name}' declares agent '{duplicate.Key}' more than once.");

        var toolsByName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var toolType in agents.SelectMany(a => a.ToolTypes).Distinct())
        {
            foreach (var tool in ToolServiceCollectionExtensions.DescribeTools(toolType))
            {
                if (toolsByName.TryGetValue(tool.Name, out var existing) && existing != toolType)
                {
                    throw new InvalidOperationException(
                        $"Application '{Name}' declares a tool named '{tool.Name}' on both {existing.Name} and {toolType.Name}.");
                }

                toolsByName[tool.Name] = toolType;
            }
        }

        foreach (var external in agents.SelectMany(a => a.ExternalTools).DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (toolsByName.TryGetValue(external.Name, out var existing))
            {
                throw new InvalidOperationException(
                    $"Application '{Name}' declares a tool named '{external.Name}' on {existing.Name} and as an external tool.");
            }
        }

        foreach (var agent in agents)
        {
            foreach (var knowledge in agent.KnowledgeNames)
            {
                if (!_knowledgeSources.Any(s => string.Equals(s.Name, knowledge, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException(
                        $"Agent '{agent.Name}' uses knowledge '{knowledge}', but no such knowledge is declared. " +
                        $"Declared knowledge: {(_knowledgeSources.Count == 0 ? "none" : string.Join(", ", _knowledgeSources.Select(s => s.Name)))}.");
                }
            }
        }

        var known = agents.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parallelNames = _steps
            .Where(s => s.Name is not null)
            .Select(s => s.Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var conditional in _steps.Where(s => s.Condition?.StepName is not null))
        {
            if (!parallelNames.Contains(conditional.Condition!.StepName!))
            {
                throw new InvalidOperationException(
                    $"Application '{Name}' has a condition on step '{conditional.Condition.StepName}', " +
                    "but no Parallel step has that name.");
            }
        }

        foreach (var step in _steps)
        {
            if (step.Agents.Count == 0)
                throw new InvalidOperationException($"Parallel step '{step.Name}' needs at least one agent.");

            foreach (var agent in step.Agents)
            {
                if (!known.Contains(agent))
                {
                    throw new InvalidOperationException(
                        $"Application '{Name}' has a step that uses agent '{agent}', but no such agent is declared. " +
                        $"Declared agents: {string.Join(", ", agents.Select(a => a.Name))}.");
                }
            }
        }

        return new PulseStackAppDefinition(Name, ProjectId, PersistPath, agents, _steps.ToArray(), _knowledgeSources.ToArray(), _serviceConfigurations.ToArray());
    }
}

/// <summary>Declares one agent of a <see cref="PulseStackAppBuilder"/> application.</summary>
public sealed class PulseStackAgentBuilder
{
    private string? _provider;
    private string? _model;
    private string? _modelName;
    private string? _instructions;
    private string? _goal;
    private string? _role;
    private Guid? _id;
    private readonly List<Type> _toolTypes = [];
    private readonly List<ToolDeclaration> _externalTools = [];
    private readonly List<string> _knowledgeNames = [];

    internal PulseStackAgentBuilder(string name) => Name = name;

    internal string Name { get; }

    /// <summary>The provider and model id, for example <c>("OpenRouter", "deepseek/deepseek-chat-v3-0324")</c>.</summary>
    public PulseStackAgentBuilder Model(string provider, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        _provider = provider;
        _model = model;
        _modelName = null;
        return this;
    }

    /// <summary>Uses a model declared on the application with <c>app.Model(name, provider, model)</c>.</summary>
    public PulseStackAgentBuilder Model(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _modelName = name;
        _provider = null;
        _model = null;
        return this;
    }

    /// <summary>The system instructions the agent follows.</summary>
    public PulseStackAgentBuilder Instructions(string instructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);

        _instructions = instructions;
        return this;
    }

    /// <summary>What the agent is trying to achieve. Defaults to its instructions.</summary>
    public PulseStackAgentBuilder Goal(string goal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        _goal = goal;
        return this;
    }

    /// <summary>The agent's role. Defaults to the agent name.</summary>
    public PulseStackAgentBuilder Role(string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        _role = role;
        return this;
    }

    /// <summary>
    /// Gives the agent the tools declared on <typeparamref name="T"/>: its public methods marked
    /// <c>[Tool]</c>. The class is registered for you, as <c>AddPulseStackTools&lt;T&gt;()</c> would,
    /// unless it is already registered in the service collection.
    /// </summary>
    public PulseStackAgentBuilder Tools<T>() where T : class => Tools(typeof(T));

    /// <inheritdoc cref="Tools{T}"/>
    public PulseStackAgentBuilder Tools(Type toolType)
    {
        ArgumentNullException.ThrowIfNull(toolType);

        if (!_toolTypes.Contains(toolType))
            _toolTypes.Add(toolType);

        return this;
    }

    /// <summary>
    /// Gives the agent a tool that is not a <c>[Tool]</c> method, such as one from an MCP server. The
    /// package that offers the tool registers its <c>ITool</c> under the same <paramref name="name"/>
    /// (with <c>app.ConfigureServices</c>); this declares it to the agent.
    /// </summary>
    public PulseStackAgentBuilder ExternalTool(string name, string description, string category = "External")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);

        if (!_externalTools.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
            _externalTools.Add(new ToolDeclaration(name, description, category));

        return this;
    }

    /// <summary>
    /// Gives the agent reference material from a source declared with <c>app.KnowledgeSource(...)</c>
    /// (or a package's equivalent). Before the agent answers, the runtime retrieves passages for its
    /// input and adds them to the prompt.
    /// </summary>
    public PulseStackAgentBuilder Knowledge(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!_knowledgeNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            _knowledgeNames.Add(name);

        return this;
    }

    /// <summary>Pins the identity of the Agent asset.</summary>
    public PulseStackAgentBuilder WithId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("The id cannot be empty.", nameof(id));

        _id = id;
        return this;
    }

    internal PulseStackAgentSpec Build(IReadOnlyDictionary<string, (string Provider, string Model)> namedModels)
    {
        if (_modelName is not null)
        {
            if (!namedModels.TryGetValue(_modelName, out var named))
            {
                throw new InvalidOperationException(
                    $"Agent '{Name}' uses model '{_modelName}', but no such model is declared. " +
                    $"Declare it with Model(\"{_modelName}\", provider, model). " +
                    $"Declared models: {(namedModels.Count == 0 ? "none" : string.Join(", ", namedModels.Keys))}.");
            }

            _provider = named.Provider;
            _model = named.Model;
        }

        if (string.IsNullOrWhiteSpace(_provider) || string.IsNullOrWhiteSpace(_model))
            throw new InvalidOperationException($"Agent '{Name}' needs a model. Call Model(provider, model) or Model(name).");

        if (string.IsNullOrWhiteSpace(_instructions))
            throw new InvalidOperationException($"Agent '{Name}' needs instructions. Call Instructions(...).");

        return new PulseStackAgentSpec(Name, _provider, _model, _instructions, _goal ?? _instructions, _role ?? Name, _id, _toolTypes.ToArray(), _knowledgeNames.ToArray(), _externalTools.ToArray());
    }
}

internal sealed record PulseStackAgentSpec(
    string Name,
    string Provider,
    string Model,
    string Instructions,
    string Goal,
    string Role,
    Guid? Id,
    IReadOnlyList<Type> ToolTypes,
    IReadOnlyList<string> KnowledgeNames,
    IReadOnlyList<ToolDeclaration> ExternalTools);

internal sealed record PulseStackKnowledgeSpec(string Name, Func<IServiceProvider, IKnowledgeSource> Create);

internal sealed record PulseStackStepSpec(
    string? Name,
    IReadOnlyList<string> Agents,
    PulseStackCondition? Condition = null,
    int MaxAttempts = 1,
    bool ForEachLine = false);

internal sealed record PulseStackAppDefinition(
    string Name,
    Guid? ProjectId,
    string? PersistPath,
    IReadOnlyList<PulseStackAgentSpec> Agents,
    IReadOnlyList<PulseStackStepSpec> Steps,
    IReadOnlyList<PulseStackKnowledgeSpec> KnowledgeSources,
    IReadOnlyList<Action<IServiceCollection, IReadOnlyList<ToolDeclaration>>> ServiceConfigurations);
