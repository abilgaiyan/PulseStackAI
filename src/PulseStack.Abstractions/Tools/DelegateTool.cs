using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PulseStack.Abstractions.Tools;

/// <summary>
/// Wraps a strongly-typed delegate as a PulseStack <see cref="ITool"/> with automatic
/// JSON input deserialization, a generated JSON Schema, and instructive validation errors.
/// </summary>
public sealed class DelegateTool<TInput, TOutput> : ITool
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private readonly Func<TInput, CancellationToken, Task<TOutput>> _handler;

    public DelegateTool(
        string name,
        string description,
        Func<TInput, CancellationToken, Task<TOutput>> handler,
        string category = "Custom",
        IReadOnlyCollection<string>? tags = null,
        ToolActionType actionType = ToolActionType.Read,
        bool requiresConfirmation = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(handler);

        Name = name;
        Description = description;
        Category = category;
        Tags = tags ?? [];
        InputSchema = BuildObjectSchema(typeof(TInput));
        _handler = handler;

        Descriptor = new ToolDescriptor
        {
            Name = name,
            Description = description,
            ActionType = actionType,
            RequiredRoles = [],
            RequiredPermissions = [],
            AllowedScopes = [],
            IsDestructive = actionType == ToolActionType.Delete,
            RequiresConfirmation = requiresConfirmation
        };
    }

    public string Name { get; }

    public string Description { get; }

    public string Category { get; }

    public bool IsEnabled => true;

    public IReadOnlyCollection<string> Tags { get; }

    public ToolDescriptor Descriptor { get; }

    /// <summary>JSON Schema describing the expected <typeparamref name="TInput"/> payload.</summary>
    public JsonObject InputSchema { get; }

    public async Task<IToolExecutionResult> ExecuteAsync(
        ToolExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        TInput? parsed;
        try
        {
            if (context.Input is TInput alreadyTyped)
            {
                parsed = alreadyTyped;
            }
            else if (context.Input is JsonElement element)
            {
                parsed = element.Deserialize<TInput>(JsonOptions);
            }
            else if (context.Input is string json && !string.IsNullOrWhiteSpace(json))
            {
                parsed = JsonSerializer.Deserialize<TInput>(json, JsonOptions);
            }
            else
            {
                return ToolExecutionResult.Failure(
                    $"Tool '{Name}' requires JSON input matching schema: {InputSchema.ToJsonString()}");
            }
        }
        catch (JsonException ex)
        {
            return ToolExecutionResult.Failure(
                $"Invalid JSON input for tool '{Name}': {ex.Message} Expected schema: {InputSchema.ToJsonString()}");
        }

        if (parsed is null)
        {
            return ToolExecutionResult.Failure(
                $"Tool '{Name}' received null input. Expected schema: {InputSchema.ToJsonString()}");
        }

        var output = await _handler(parsed, cancellationToken).ConfigureAwait(false);
        return ToolExecutionResult<TOutput>.Success(output);
    }

    private const int MaxSchemaDepth = 4;

    private static JsonObject BuildObjectSchema(Type type, int depth = 0)
    {
        var properties = new JsonObject();
        var required = new JsonArray();

        foreach (var prop in type.GetProperties())
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
                continue;

            var jsonName = prop.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                           ?? JsonOptions.PropertyNamingPolicy?.ConvertName(prop.Name)
                           ?? prop.Name;
            properties[jsonName] = BuildTypeSchema(prop.PropertyType, depth + 1);

            var isNullableValue = Nullable.GetUnderlyingType(prop.PropertyType) is not null;
            var isNullableReference = !prop.PropertyType.IsValueType &&
                                      new NullabilityInfoContext().Create(prop).ReadState == NullabilityState.Nullable;
            if (!isNullableValue && !isNullableReference)
                required.Add(jsonName);
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false
        };

        if (required.Count > 0)
            schema["required"] = required;

        return schema;
    }

    private static JsonObject BuildTypeSchema(Type type, int depth)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsEnum)
        {
            var names = new JsonArray();
            foreach (var name in Enum.GetNames(type))
                names.Add(name);

            return new JsonObject { ["type"] = "string", ["enum"] = names };
        }

        var simple = MapSimpleType(type);
        if (simple is not null)
            return new JsonObject { ["type"] = simple };

        if (IsDictionary(type))
            return new JsonObject { ["type"] = "object" };

        var elementType = type.IsArray
            ? type.GetElementType()
            : type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
                ? type.GetGenericArguments().FirstOrDefault()
                : null;

        if (type.IsArray || (elementType is not null && type != typeof(string)))
        {
            var array = new JsonObject { ["type"] = "array" };
            if (elementType is not null)
                array["items"] = BuildTypeSchema(elementType, depth + 1);
            return array;
        }

        // Nested objects: describe their properties, but stop at a fixed depth so that
        // recursive types cannot expand forever.
        return depth >= MaxSchemaDepth
            ? new JsonObject { ["type"] = "object" }
            : BuildObjectSchema(type, depth);
    }

    private static bool IsDictionary(Type type)
        => typeof(System.Collections.IDictionary).IsAssignableFrom(type) ||
           type.GetInterfaces().Append(type).Any(candidate =>
               candidate.IsGenericType &&
               candidate.GetGenericTypeDefinition() is var definition &&
               (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>)));

    private static string? MapSimpleType(Type type)
    {
        if (type == typeof(string) || type == typeof(Guid) || type == typeof(DateTimeOffset) ||
            type == typeof(DateTime) || type == typeof(Uri))
            return "string";
        if (type == typeof(bool))
            return "boolean";
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
            return "integer";
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
            return "number";
        return null;
    }
}
