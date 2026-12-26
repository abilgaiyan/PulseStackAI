using System.Text;

namespace PulseStack.Agents.Runtime.Tools;

/// <summary>
/// Incremental filter for streamed model text. Text outside JSON objects is released at once;
/// from a '{' the text is held until the object closes. An object that contains a tool call
/// (as <see cref="ToolCallParser"/> sees it) is withheld, anything else is released unchanged.
/// </summary>
internal sealed class ToolCallTextFilter
{
    private readonly StringBuilder _held = new();
    private bool _holding;

    public int WithheldToolCalls { get; private set; }

    public string Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
            return string.Empty;

        var released = new StringBuilder();
        var pending = chunk;

        while (pending.Length > 0)
        {
            if (!_holding)
            {
                var open = pending.IndexOf('{');
                if (open < 0)
                {
                    released.Append(pending);
                    break;
                }

                released.Append(pending, 0, open);
                _held.Clear();
                _holding = true;
                pending = pending[open..];
            }

            _held.Append(pending);
            pending = string.Empty;

            var text = _held.ToString();
            var end = ToolCallParser.FindObjectEnd(text, 0);
            if (end < 0)
                break; // object still open: keep holding

            var objectText = text[..(end + 1)];
            var remainder = text[(end + 1)..];
            var calls = ToolCallParser.Extract(objectText).Count;

            if (calls > 0)
                WithheldToolCalls += calls;
            else
                released.Append(objectText);

            _held.Clear();
            _holding = false;
            pending = remainder;
        }

        return released.ToString();
    }

    /// <summary>Releases whatever is still held (an object that never closed is plain text).</summary>
    public string Complete()
    {
        var rest = _held.ToString();
        _held.Clear();
        _holding = false;
        return rest;
    }
}
