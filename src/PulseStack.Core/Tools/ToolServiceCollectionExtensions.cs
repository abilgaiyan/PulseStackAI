using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseStack.Abstractions.Tools;

namespace PulseStack.Core.Tools;

public static class ToolServiceCollectionExtensions
{
    /// <summary>
    /// Registers every public method of <typeparamref name="T"/> marked with
    /// <see cref="ToolAttribute"/> as an <see cref="ITool"/>.
    /// </summary>
    /// <remarks>
    /// Instance methods run on a singleton <typeparamref name="T"/> resolved from the container, so
    /// the class can take dependencies in its constructor. Invalid signatures throw here, at
    /// registration time, not when the model first calls the tool.
    /// </remarks>
    /// <example>
    /// <code>
    /// public sealed class InvoiceTools
    /// {
    ///     [Tool("Looks up an invoice by id.")]
    ///     public Task&lt;InvoiceSummary&gt; LookupInvoiceAsync(InvoiceRequest request, CancellationToken ct) => ...;
    /// }
    ///
    /// services.AddPulseStackTools&lt;InvoiceTools&gt;();
    /// </code>
    /// </example>
    public static IServiceCollection AddPulseStackTools<T>(this IServiceCollection services)
        where T : class
        => services.AddPulseStackTools(typeof(T));

    public static IServiceCollection AddPulseStackTools(
        this IServiceCollection services,
        Type toolType)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(toolType);

        var tools = toolType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<ToolAttribute>()))
            .Where(x => x.Attribute is not null)
            .ToList();

        if (tools.Count == 0)
        {
            throw new InvalidOperationException(
                $"{toolType.Name} has no public methods marked with [Tool].");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shapes = new List<(MethodInfo Method, ToolAttribute Attribute, string Name, ToolShape Shape)>();

        foreach (var (method, attribute) in tools)
        {
            var name = attribute!.Name ?? DefaultName(method);
            if (!names.Add(name))
            {
                throw new InvalidOperationException(
                    $"{toolType.Name} declares more than one tool named '{name}'.");
            }

            shapes.Add((method, attribute!, name, Inspect(toolType, method)));
        }

        if (shapes.Any(x => !x.Method.IsStatic))
            services.TryAddSingleton(toolType);

        foreach (var (method, attribute, name, shape) in shapes)
        {
            var create = typeof(ToolServiceCollectionExtensions)
                .GetMethod(nameof(CreateTool), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(shape.InputType, shape.OutputType);

            services.AddSingleton<ITool>(provider =>
                (ITool)create.Invoke(null, new object?[] { provider, toolType, method, attribute, name, shape.HasCancellationToken })!);
        }

        return services;
    }

    /// <summary>
    /// Describes the tools a <c>[Tool]</c> class declares (name, description, category) without registering them.
    /// </summary>
    public static IReadOnlyList<ToolDeclaration> DescribeTools(Type toolType)
    {
        ArgumentNullException.ThrowIfNull(toolType);

        var descriptors = toolType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<ToolAttribute>()))
            .Where(x => x.Attribute is not null)
            .Select(x => new ToolDeclaration(
                x.Attribute!.Name ?? DefaultName(x.Method),
                x.Attribute.Description,
                x.Attribute.Category))
            .ToList();

        if (descriptors.Count == 0)
        {
            throw new InvalidOperationException(
                $"{toolType.Name} has no public methods marked with [Tool].");
        }

        return descriptors;
    }

    private static string DefaultName(MethodInfo method)
        => method.Name.Length > "Async".Length && method.Name.EndsWith("Async", StringComparison.Ordinal)
            ? method.Name[..^"Async".Length]
            : method.Name;

    private sealed record ToolShape(Type InputType, Type OutputType, bool HasCancellationToken);

    private static ToolShape Inspect(Type toolType, MethodInfo method)
    {
        var label = $"{toolType.Name}.{method.Name}";

        if (method.IsGenericMethodDefinition)
            throw new InvalidOperationException($"{label}: a [Tool] method cannot be generic.");

        var parameters = method.GetParameters();
        var hasToken = parameters.Length == 2 && parameters[1].ParameterType == typeof(CancellationToken);

        if (parameters.Length is < 1 or > 2 || (parameters.Length == 2 && !hasToken))
        {
            throw new InvalidOperationException(
                $"{label}: a [Tool] method takes one input parameter, optionally followed by a CancellationToken.");
        }

        var input = parameters[0].ParameterType;
        if (input.IsByRef || input == typeof(CancellationToken))
            throw new InvalidOperationException($"{label}: the first parameter must be the tool input type.");

        var returnType = method.ReturnType;
        Type output;

        if (returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            throw new InvalidOperationException(
                $"{label}: a [Tool] method must return a value (T, Task<T> or ValueTask<T>).");
        }
        else if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            output = returnType.GetGenericArguments()[0];
        }
        else if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            output = returnType.GetGenericArguments()[0];
        }
        else
        {
            output = returnType;
        }

        return new ToolShape(input, output, hasToken);
    }

    private static ITool CreateTool<TInput, TOutput>(
        IServiceProvider provider,
        Type toolType,
        MethodInfo method,
        ToolAttribute attribute,
        string name,
        bool hasCancellationToken)
    {
        return new DelegateTool<TInput, TOutput>(
            name,
            attribute.Description,
            async (input, cancellationToken) =>
            {
                var target = method.IsStatic ? null : provider.GetRequiredService(toolType);
                var arguments = hasCancellationToken
                    ? new object?[] { input, cancellationToken }
                    : new object?[] { input };

                object? result;
                try
                {
                    result = method.Invoke(target, arguments);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }

                return result switch
                {
                    Task<TOutput> task => await task.ConfigureAwait(false),
                    ValueTask<TOutput> valueTask => await valueTask.ConfigureAwait(false),
                    _ => (TOutput)result!
                };
            },
            attribute.Category,
            attribute.Tags,
            attribute.ActionType,
            attribute.RequiresConfirmation);
    }
}
