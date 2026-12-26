using System.Text.Json;
using PulseStack.Agents.Models;

namespace PulseStack.Agents.Runtime.Tools;

/// <summary>
/// Finds tool-call JSON objects in model output.
/// </summary>
/// <remarks>
/// A call is a JSON object with a string <c>tool</c> property and an <c>input</c> property.
/// <c>input</c> may be a string, or a JSON object/array, which is passed to the tool as its raw
/// JSON text so that typed tools can deserialize it. Braces inside JSON strings are handled.
/// </remarks>
internal static class ToolCallParser
{
    public static IReadOnlyCollection<ToolCall> Extract(string? text)
    {
        var results = new List<ToolCall>();

        if (string.IsNullOrWhiteSpace(text))
            return results;

        var position = 0;

        while (position < text.Length)
        {
            var start = text.IndexOf('{', position);
            if (start < 0)
                break;

            var end = FindObjectEnd(text, start);
            if (end >= 0 && TryParse(text.AsSpan(start, end - start + 1), out var call))
            {
                results.Add(call);
                position = end + 1;
            }
            else
            {
                // Not a tool call here; keep scanning inside, in case it wraps one.
                position = start + 1;
            }
        }

        return results;
    }

    internal static int FindObjectEnd(string text, int start)
    {
        var depth = 0;
        var inString = false;

        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];

            if (inString)
            {
                if (c == '\\')
                    i++;
                else if (c == '"')
                    inString = false;

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                        return i;
                    break;
            }
        }

        return -1;
    }

    private static bool TryParse(ReadOnlySpan<char> candidate, out ToolCall call)
    {
        call = default!;

        try
        {
            using var document = JsonDocument.Parse(candidate.ToString());

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            string? tool = null;
            var input = string.Empty;
            var hasInput = false;

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("tool") ||
                    string.Equals(property.Name, "tool", StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                        return false;

                    tool = property.Value.GetString();
                }
                else if (string.Equals(property.Name, "input", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasInput || property.Value.ValueKind == JsonValueKind.Null)
                        return false;

                    hasInput = true;
                    input = property.Value.ValueKind switch
                    {
                        JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                        _ => property.Value.GetRawText()
                    };
                }
            }

            if (string.IsNullOrWhiteSpace(tool) || !hasInput)
                return false;

            call = new ToolCall { Tool = tool, Input = input };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
