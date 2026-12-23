using System.Text.Json;
using System.Text.Json.Nodes;

namespace PulseStack.Abstractions.Tools;

/// <summary>
/// Wraps a strongly-typed delegate as a PulseStack <see cref="ITool"/> with automatic
/// JSON input deserialization, a generated JSON Schema, and instructive validation errors.
/// </summary>
public sealed class DelegateTool<TInput, TOutput> : ITool
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Func<TInput, CancellationToken, Task<TOutput>> _handler;

    public DelegateTool(
        string name,
        string description,
        Func<TInput, CancellationToken, Task<TOutput>> handler,
        string category = "Custom",
        IReadOnlyCollection<string>? tags = null,
        ToolActionType actionType = ToolActionType.Read)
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
            RequiresConfirmation = false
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

    private static JsonObject BuildObjectSchema(Type type)
    {
        var properties = new JsonObject();
        var required = new JsonArray();

        foreach (var prop in type.GetProperties())
        {
            if (!prop.CanRead)
                continue;

            var jsonName = JsonNamingPolicy.CamelCase.ConvertName(prop.Name);
            properties[jsonName] = new JsonObject
            {
                ["type"] = MapJsonType(Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType)
            };

            if (Nullable.GetUnderlyingType(prop.PropertyType) is null)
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

    private static string MapJsonType(Type type)
    {
        if (type == typeof(string) || type == typeof(Guid) || type == typeof(DateTimeOffset))
            return "string";
        if (type == typeof(bool))
            return "boolean";
        if (type == typeof(int) || type == typeof(long))
            return "integer";
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
            return "number";
        if (type.IsArray)
            return "array";
        return "object";
    }
}
