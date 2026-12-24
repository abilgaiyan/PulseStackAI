
namespace PulseStack.Abstractions.Tools;
public interface ITool
{
    string Name { get; }

    string Description { get; }

    string Category { get; }
    bool IsEnabled => true;
    IReadOnlyCollection<string> Tags { get; }
    ToolDescriptor Descriptor { get; }

    /// <summary>
    /// Optional JSON Schema for the tool's input. When present, it is shown to the model and
    /// the model is asked to pass <c>input</c> as a JSON object matching it.
    /// </summary>
    System.Text.Json.Nodes.JsonObject? InputSchema => null;

    Task<IToolExecutionResult> ExecuteAsync(
        ToolExecutionContext context,
        CancellationToken cancellationToken = default);
}
