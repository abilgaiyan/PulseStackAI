using System.Globalization;
using PulseStack.Abstractions.Tools;

namespace PulseStack.Tools.BuiltIn;

public sealed class CalculatorTool : ITool
{
    public string Name => "calculator";

    public string Description => "Evaluates basic arithmetic expressions (+, -, *, /, parentheses).";

    public string Category => "Utility";

    public bool IsEnabled => true;

    public IReadOnlyCollection<string> Tags => ["utility", "math"];

    public ToolDescriptor Descriptor => new()
    {
        Name = Name,
        Description = Description,
        ActionType = ToolActionType.Read,
        RequiredRoles = [],
        RequiredPermissions = [],
        AllowedScopes = [],
        IsDestructive = false,
        RequiresConfirmation = false
    };

    public Task<IToolExecutionResult> ExecuteAsync(
        ToolExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var expression = context.Input?.ToString();
        if (string.IsNullOrWhiteSpace(expression))
        {
            return Task.FromResult<IToolExecutionResult>(
                ToolExecutionResult<string>.Failure(
                    "Expression is required. Provide an arithmetic expression such as \"(12 + 8) / 4\"."));
        }

        try
        {
            var result = ExpressionParser.Evaluate(expression);
            return Task.FromResult<IToolExecutionResult>(
                ToolExecutionResult<double>.Success(result));
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException or OverflowException)
        {
            return Task.FromResult<IToolExecutionResult>(
                ToolExecutionResult.Failure(
                    $"Invalid expression. {ex.Message} Use only numbers, +, -, *, /, and parentheses."));
        }
    }

    private ref struct ExpressionParser(ReadOnlySpan<char> input)
    {
        private readonly ReadOnlySpan<char> _input = input;
        private int _pos = 0;

        public static double Evaluate(string expression)
        {
            if (expression.Length > 256)
                throw new FormatException("Expression exceeds 256 characters.");

            var parser = new ExpressionParser(expression.AsSpan());
            var value = parser.ParseAdditive();
            parser.SkipWhitespace();

            if (parser._pos < parser._input.Length)
                throw new FormatException($"Unexpected character '{parser._input[parser._pos]}' at position {parser._pos}.");

            if (!double.IsFinite(value))
                throw new OverflowException("Expression produced a non-finite result.");

            return value;
        }

        private double ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (true)
            {
                SkipWhitespace();
                if (TryConsume('+'))
                    left += ParseMultiplicative();
                else if (TryConsume('-'))
                    left -= ParseMultiplicative();
                else
                    return left;
            }
        }

        private double ParseMultiplicative()
        {
            var left = ParseUnary();
            while (true)
            {
                SkipWhitespace();
                if (TryConsume('*'))
                    left *= ParseUnary();
                else if (TryConsume('/'))
                {
                    var right = ParseUnary();
                    if (right == 0d)
                        throw new DivideByZeroException("Division by zero is not allowed.");
                    left /= right;
                }
                else
                    return left;
            }
        }

        private double ParseUnary()
        {
            SkipWhitespace();
            if (TryConsume('+'))
                return ParseUnary();
            if (TryConsume('-'))
                return -ParseUnary();
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWhitespace();
            if (TryConsume('('))
            {
                var inner = ParseAdditive();
                SkipWhitespace();
                if (!TryConsume(')'))
                    throw new FormatException("Missing closing parenthesis ')'.");
                return inner;
            }

            var start = _pos;
            var hasDot = false;
            while (_pos < _input.Length)
            {
                var ch = _input[_pos];
                if (char.IsAsciiDigit(ch))
                {
                    _pos++;
                }
                else if (ch == '.' && !hasDot)
                {
                    hasDot = true;
                    _pos++;
                }
                else
                {
                    break;
                }
            }

            if (_pos == start)
                throw new FormatException($"Expected a number or '(' at position {_pos}.");

            var slice = _input[start.._pos];
            if (!double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new FormatException($"Could not parse number '{slice.ToString()}'.");

            return number;
        }

        private void SkipWhitespace()
        {
            while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos]))
                _pos++;
        }

        private bool TryConsume(char expected)
        {
            if (_pos < _input.Length && _input[_pos] == expected)
            {
                _pos++;
                return true;
            }
            return false;
        }
    }
}
