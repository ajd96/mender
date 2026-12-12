using System.Text;
using System.Text.RegularExpressions;

namespace Mender.Hl7.V2.Transform.Internal;

/// <summary>A compiled <c>when</c> condition.</summary>
internal abstract class Predicate
{
    public abstract bool Evaluate(ExecutionContext context, Scope? scope);
}

internal sealed class OrPredicate(Predicate left, Predicate right) : Predicate
{
    public override bool Evaluate(ExecutionContext context, Scope? scope) =>
        left.Evaluate(context, scope) || right.Evaluate(context, scope);
}

internal sealed class AndPredicate(Predicate left, Predicate right) : Predicate
{
    public override bool Evaluate(ExecutionContext context, Scope? scope) =>
        left.Evaluate(context, scope) && right.Evaluate(context, scope);
}

internal sealed class NotPredicate(Predicate inner) : Predicate
{
    public override bool Evaluate(ExecutionContext context, Scope? scope) => !inner.Evaluate(context, scope);
}

/// <summary><c>exists path</c>: true when any addressed value is present or HL7 null.</summary>
internal sealed class ExistsPredicate(Hl7Path path) : Predicate
{
    public override bool Evaluate(ExecutionContext context, Scope? scope)
    {
        foreach (var value in PathResolver.Read(context.Message, path, scope))
        {
            if (value.State != Hl7ValueState.Empty)
            {
                return true;
            }
        }

        return false;
    }
}

internal enum ComparisonKind
{
    Equal,
    NotEqual,
    StartsWith,
    Matches,
    In,
}

/// <summary>
/// A comparison of the plain text at a path with literals. With a <c>[*]</c> path it is true when any value
/// matches; <c>!=</c> is the negation of <c>==</c>.
/// </summary>
internal sealed class ComparisonPredicate(Hl7Path path, ComparisonKind kind, string[] literals, Regex? regex) : Predicate
{
    public override bool Evaluate(ExecutionContext context, Scope? scope)
    {
        var any = false;
        foreach (var value in PathResolver.Read(context.Message, path, scope))
        {
            if (Matches(context, value.Text))
            {
                any = true;
                break;
            }
        }

        return kind == ComparisonKind.NotEqual ? !any : any;
    }

    private bool Matches(ExecutionContext context, string text)
    {
        switch (kind)
        {
            case ComparisonKind.Equal:
            case ComparisonKind.NotEqual:
                return string.Equals(text, literals[0], StringComparison.Ordinal);
            case ComparisonKind.StartsWith:
                return text.StartsWith(literals[0], StringComparison.Ordinal);
            case ComparisonKind.In:
                foreach (var literal in literals)
                {
                    if (string.Equals(text, literal, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            default:
                try
                {
                    return regex!.IsMatch(text);
                }
                catch (RegexMatchTimeoutException)
                {
                    context.Fail(Hl7Diagnostic.Error(
                        TransformDiagnosticCodes.RegexTimeout,
                        "A regular expression in a condition timed out.",
                        context.CurrentLocation));
                    return false;
                }
        }
    }
}

/// <summary>
/// Parses the predicate language:
/// <code>
/// expr  := and ('or' and)*
/// and   := unary ('and' unary)*
/// unary := 'not' unary | 'exists' path | '(' expr ')' | cmp
/// cmp   := path ('==' | '!=' | 'startsWith' | 'matches') literal
///        | path 'in' '[' literal (',' literal)* ']'
/// </code>
/// Literals are single-quoted; a quote inside one is doubled (<c>'O''BRIEN'</c>).
/// </summary>
internal sealed class PredicateParser
{
    private const int MaxDepth = 32;

    private readonly string _text;
    private readonly TimeSpan _regexTimeout;
    private readonly List<Token> _tokens = [];
    private int _position;
    private int _depth;

    private PredicateParser(string text, TimeSpan regexTimeout)
    {
        _text = text;
        _regexTimeout = regexTimeout;
    }

    private enum TokenKind
    {
        Word,
        Literal,
        Equal,
        NotEqual,
        OpenParen,
        CloseParen,
        OpenBracket,
        CloseBracket,
        Comma,
        End,
    }

    /// <summary>Parses a condition. On failure returns null with a fixed error text that never echoes literals.</summary>
    public static Predicate? TryParse(string text, TimeSpan regexTimeout, out string? error, out string? errorCode)
    {
        var parser = new PredicateParser(text, regexTimeout);
        errorCode = TransformDiagnosticCodes.InvalidPredicate;
        try
        {
            parser.Tokenize();
            var result = parser.ParseExpression();
            parser.Expect(TokenKind.End, "Unexpected text after the end of the condition.");
            error = null;
            return result;
        }
        catch (PredicateSyntaxException ex)
        {
            error = ex.Message;
            errorCode = ex.Code;
            return null;
        }
    }

    private void Tokenize()
    {
        var i = 0;
        while (i < _text.Length)
        {
            var c = _text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            switch (c)
            {
                case '(':
                    _tokens.Add(new Token(TokenKind.OpenParen, string.Empty, i++));
                    continue;
                case ')':
                    _tokens.Add(new Token(TokenKind.CloseParen, string.Empty, i++));
                    continue;
                case '[':
                    _tokens.Add(new Token(TokenKind.OpenBracket, string.Empty, i++));
                    continue;
                case ']':
                    _tokens.Add(new Token(TokenKind.CloseBracket, string.Empty, i++));
                    continue;
                case ',':
                    _tokens.Add(new Token(TokenKind.Comma, string.Empty, i++));
                    continue;
                case '=' when i + 1 < _text.Length && _text[i + 1] == '=':
                    _tokens.Add(new Token(TokenKind.Equal, string.Empty, i));
                    i += 2;
                    continue;
                case '!' when i + 1 < _text.Length && _text[i + 1] == '=':
                    _tokens.Add(new Token(TokenKind.NotEqual, string.Empty, i));
                    i += 2;
                    continue;
                case '\'':
                    i = ReadLiteral(i);
                    continue;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                i = ReadWord(i);
                continue;
            }

            throw Syntax($"Unexpected character at position {i + 1}.");
        }

        _tokens.Add(new Token(TokenKind.End, string.Empty, _text.Length));
    }

    private int ReadLiteral(int start)
    {
        var builder = new StringBuilder();
        var i = start + 1;
        while (i < _text.Length)
        {
            if (_text[i] == '\'')
            {
                if (i + 1 < _text.Length && _text[i + 1] == '\'')
                {
                    builder.Append('\'');
                    i += 2;
                    continue;
                }

                _tokens.Add(new Token(TokenKind.Literal, builder.ToString(), start));
                return i + 1;
            }

            builder.Append(_text[i++]);
        }

        throw Syntax($"Unterminated literal starting at position {start + 1}.");
    }

    // A word is a keyword or a path. Brackets belong to a word only when they follow word characters
    // (PID-3[*].1), so the list in "x in ['a']" still tokenizes as brackets.
    private int ReadWord(int start)
    {
        var i = start;
        while (i < _text.Length)
        {
            var c = _text[i];
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '/')
            {
                i++;
            }
            else if (c == '[')
            {
                var close = _text.IndexOf(']', i);
                if (close < 0)
                {
                    throw Syntax($"Unclosed '[' at position {i + 1}.");
                }

                i = close + 1;
            }
            else
            {
                break;
            }
        }

        _tokens.Add(new Token(TokenKind.Word, _text[start..i], start));
        return i;
    }

    private Predicate ParseExpression()
    {
        if (++_depth > MaxDepth)
        {
            throw Syntax("The condition is nested too deeply.");
        }

        var left = ParseAnd();
        while (IsKeyword("or"))
        {
            _position++;
            left = new OrPredicate(left, ParseAnd());
        }

        _depth--;
        return left;
    }

    private Predicate ParseAnd()
    {
        var left = ParseUnary();
        while (IsKeyword("and"))
        {
            _position++;
            left = new AndPredicate(left, ParseUnary());
        }

        return left;
    }

    private Predicate ParseUnary()
    {
        if (IsKeyword("not"))
        {
            _position++;
            if (++_depth > MaxDepth)
            {
                throw Syntax("The condition is nested too deeply.");
            }

            var inner = ParseUnary();
            _depth--;
            return new NotPredicate(inner);
        }

        if (IsKeyword("exists"))
        {
            _position++;
            return new ExistsPredicate(ParsePath());
        }

        if (Current.Kind == TokenKind.OpenParen)
        {
            _position++;
            var inner = ParseExpression();
            Expect(TokenKind.CloseParen, "Expected ')'.");
            return inner;
        }

        return ParseComparison();
    }

    private Predicate ParseComparison()
    {
        var path = ParsePath();
        var token = Current;
        _position++;
        switch (token.Kind)
        {
            case TokenKind.Equal:
                return new ComparisonPredicate(path, ComparisonKind.Equal, [ParseLiteral()], null);
            case TokenKind.NotEqual:
                return new ComparisonPredicate(path, ComparisonKind.NotEqual, [ParseLiteral()], null);
            case TokenKind.Word when token.Text == "startsWith":
                return new ComparisonPredicate(path, ComparisonKind.StartsWith, [ParseLiteral()], null);
            case TokenKind.Word when token.Text == "matches":
                var pattern = ParseLiteral();
                if (!RegexFactory.TryCreate(pattern, _regexTimeout, out var regex))
                {
                    throw new PredicateSyntaxException(
                        TransformDiagnosticCodes.InvalidRegex,
                        "The pattern after 'matches' is not a valid non-backtracking regular expression.");
                }

                return new ComparisonPredicate(path, ComparisonKind.Matches, [pattern], regex);
            case TokenKind.Word when token.Text == "in":
                Expect(TokenKind.OpenBracket, "Expected '[' after 'in'.");
                var literals = new List<string> { ParseLiteral() };
                while (Current.Kind == TokenKind.Comma)
                {
                    _position++;
                    literals.Add(ParseLiteral());
                }

                Expect(TokenKind.CloseBracket, "Expected ']' to close the list.");
                return new ComparisonPredicate(path, ComparisonKind.In, [.. literals], null);
            default:
                throw Syntax($"Expected '==', '!=', 'startsWith', 'matches' or 'in' at position {token.Position + 1}.");
        }
    }

    private Hl7Path ParsePath()
    {
        var token = Current;
        if (token.Kind != TokenKind.Word || IsReserved(token.Text))
        {
            throw Syntax($"Expected a path at position {token.Position + 1}.");
        }

        _position++;
        if (!PathResolver.TryParseValuePath(token.Text, out var path, out _))
        {
            throw new PredicateSyntaxException(TransformDiagnosticCodes.InvalidPath, $"The path at position {token.Position + 1} is not valid.");
        }

        return path;
    }

    private string ParseLiteral()
    {
        var token = Current;
        if (token.Kind != TokenKind.Literal)
        {
            throw Syntax($"Expected a quoted literal at position {token.Position + 1}.");
        }

        _position++;
        return token.Text;
    }

    private void Expect(TokenKind kind, string message)
    {
        if (Current.Kind != kind)
        {
            throw Syntax(message);
        }

        _position++;
    }

    private Token Current => _tokens[_position];

    private bool IsKeyword(string keyword) => Current.Kind == TokenKind.Word && Current.Text == keyword;

    private static bool IsReserved(string word) =>
        word is "and" or "or" or "not" or "exists" or "in" or "startsWith" or "matches";

    private static PredicateSyntaxException Syntax(string message) =>
        new(TransformDiagnosticCodes.InvalidPredicate, message);

    private readonly record struct Token(TokenKind Kind, string Text, int Position);

    private sealed class PredicateSyntaxException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }
}

internal static class RegexFactory
{
    public static bool TryCreate(string pattern, TimeSpan timeout, out Regex regex)
    {
        try
        {
            regex = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, timeout);
            return true;
        }
        catch (ArgumentException)
        {
            regex = null!;
            return false;
        }
        catch (NotSupportedException)
        {
            regex = null!;
            return false;
        }
    }
}
