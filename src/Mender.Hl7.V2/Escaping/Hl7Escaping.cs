using System.Globalization;
using System.Net;
using System.Text;

namespace Mender.Hl7.V2;

/// <summary>How a value passed to an edit method is treated.</summary>
public enum EscapeMode
{
    /// <summary>The value is plain text; delimiters and line breaks are escaped (the default).</summary>
    Escape = 0,

    /// <summary>
    /// The value is already in ER7 form and is written as given. Use this to write a composite such as
    /// <c>ADT^A01^ADT_A01</c> in one call. The caller must use the message's delimiters.
    /// </summary>
    Raw = 1,
}

/// <summary>Kinds of token in escaped HL7 text.</summary>
public enum Hl7TextTokenKind
{
    /// <summary>Literal text, already unescaped.</summary>
    Text,

    /// <summary><c>\.br\</c> or <c>\.sp\</c>: a line break.</summary>
    LineBreak,

    /// <summary><c>\H\</c>: start highlighting.</summary>
    HighlightOn,

    /// <summary><c>\N\</c>: normal text, end highlighting.</summary>
    HighlightOff,

    /// <summary>Another formatting command (<c>\.in\</c>, <c>\.ti\</c>, <c>\.ce\</c>, <c>\.fi\</c>, <c>\.nf\</c>, <c>\.sk\</c>).</summary>
    Formatting,

    /// <summary>A character-set switch (<c>\Cxxyy\</c> or <c>\Mxxyyzz\</c>).</summary>
    CharacterSet,

    /// <summary>A locally defined (<c>\Zxx\</c>) or unrecognised escape, kept verbatim including its escape characters.</summary>
    Verbatim,
}

/// <summary>One token of escaped HL7 text.</summary>
/// <param name="Kind">Token kind.</param>
/// <param name="Value">Unescaped text for <see cref="Hl7TextTokenKind.Text"/>; the escape contents otherwise.</param>
public readonly record struct Hl7TextToken(Hl7TextTokenKind Kind, string Value);

/// <summary>Decodes <c>\Xhh\</c> hexadecimal escapes into text.</summary>
public interface ICharsetEscapeDecoder
{
    /// <summary>Decodes the bytes of a hexadecimal escape.</summary>
    string Decode(ReadOnlySpan<byte> bytes);
}

/// <summary>Decodes hexadecimal escapes as UTF-8 when valid, otherwise as ISO 8859-1.</summary>
public sealed class DefaultCharsetEscapeDecoder : ICharsetEscapeDecoder
{
    /// <summary>Shared instance.</summary>
    public static DefaultCharsetEscapeDecoder Instance { get; } = new();

    /// <inheritdoc />
    public string Decode(ReadOnlySpan<byte> bytes) =>
        System.Text.Unicode.Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
}

/// <summary>
/// HL7 v2 escape handling: <c>\F\ \S\ \T\ \R\ \E\ \P\</c>, <c>\Xhh\</c>, formatting commands
/// (<c>\H\ \N\ \.br\ \.sp\</c> and others), character-set switches (<c>\C\ \M\</c>) and local escapes (<c>\Z\</c>).
/// </summary>
public static class Hl7Escaping
{
    /// <summary>The largest number of line breaks or spaces one formatting command may expand to.</summary>
    public const int MaxFormattingExpansion = 64;

    /// <summary>
    /// Escapes plain text so it can be written into a field. Delimiters become escape sequences and
    /// CR and LF become <c>\X0D\</c> and <c>\X0A\</c>, so a value can never end a segment.
    /// </summary>
    public static string Escape(ReadOnlySpan<char> value, EncodingCharacters delimiters)
    {
        Span<char> special = stackalloc char[8];
        var count = FillSpecial(special, delimiters);
        if (value.IndexOfAny(special[..count]) < 0)
        {
            return new string(value);
        }

        var sb = new StringBuilder(value.Length + 16);
        var e = delimiters.Escape;
        foreach (var c in value)
        {
            if (c == delimiters.Field)
            {
                sb.Append(e).Append('F').Append(e);
            }
            else if (c == delimiters.Component)
            {
                sb.Append(e).Append('S').Append(e);
            }
            else if (c == delimiters.SubComponent)
            {
                sb.Append(e).Append('T').Append(e);
            }
            else if (c == delimiters.Repetition)
            {
                sb.Append(e).Append('R').Append(e);
            }
            else if (c == e)
            {
                sb.Append(e).Append('E').Append(e);
            }
            else if (delimiters.Truncation is { } t && c == t)
            {
                sb.Append(e).Append('P').Append(e);
            }
            else if (c == '\r')
            {
                sb.Append(e).Append("X0D").Append(e);
            }
            else if (c == '\n')
            {
                sb.Append(e).Append("X0A").Append(e);
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Unescapes ER7 text into plain text. Line-break commands become <c>\n</c>; other formatting
    /// commands and character-set switches are dropped; local (<c>\Z\</c>) and unknown escapes are kept verbatim.
    /// </summary>
    public static string Unescape(ReadOnlySpan<char> raw, EncodingCharacters delimiters, ICharsetEscapeDecoder? decoder = null)
    {
        if (raw.IndexOf(delimiters.Escape) < 0)
        {
            return new string(raw);
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var token in Tokenize(raw, delimiters, decoder))
        {
            switch (token.Kind)
            {
                case Hl7TextTokenKind.Text:
                    sb.Append(token.Value);
                    break;
                case Hl7TextTokenKind.LineBreak:
                    sb.Append('\n', LineBreakCount(token.Value));
                    break;
                case Hl7TextTokenKind.Formatting:
                    var spaces = SkipCount(token.Value);
                    if (spaces > 0)
                    {
                        sb.Append(' ', spaces);
                    }

                    break;
                case Hl7TextTokenKind.Verbatim:
                    sb.Append(delimiters.Escape).Append(token.Value).Append(delimiters.Escape);
                    break;
                default:
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Splits escaped ER7 text into tokens, for rendering formatted text (FT, TX).</summary>
    public static IReadOnlyList<Hl7TextToken> Tokenize(ReadOnlySpan<char> raw, EncodingCharacters delimiters, ICharsetEscapeDecoder? decoder = null)
    {
        decoder ??= DefaultCharsetEscapeDecoder.Instance;
        var tokens = new List<Hl7TextToken>();
        var text = new StringBuilder();
        var esc = delimiters.Escape;
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c != esc)
            {
                text.Append(c);
                i++;
                continue;
            }

            var close = raw[(i + 1)..].IndexOf(esc);
            if (close < 0)
            {
                // Unterminated escape: keep the rest literally.
                text.Append(raw[i..]);
                break;
            }

            var seq = raw.Slice(i + 1, close);
            i += close + 2;
            if (seq.IsEmpty)
            {
                // Two escape characters in a row: not a valid sequence, keep literally.
                text.Append(esc).Append(esc);
                continue;
            }

            var single = TryMapSingle(seq, delimiters);
            if (single is { } ch)
            {
                text.Append(ch);
                continue;
            }

            if (seq[0] == 'X')
            {
                if (TryDecodeHex(seq[1..], decoder, out var decoded))
                {
                    text.Append(decoded);
                }
                else
                {
                    Flush(tokens, text);
                    tokens.Add(new Hl7TextToken(Hl7TextTokenKind.Verbatim, new string(seq)));
                }

                continue;
            }

            Flush(tokens, text);
            tokens.Add(Classify(seq));
        }

        Flush(tokens, text);
        return tokens;
    }

    /// <summary>Renders escaped formatted text (FT, TX) as HTML. Text is HTML-encoded.</summary>
    public static string ToHtml(ReadOnlySpan<char> raw, EncodingCharacters delimiters, ICharsetEscapeDecoder? decoder = null)
    {
        var sb = new StringBuilder(raw.Length + 32);
        var highlighted = false;
        foreach (var token in Tokenize(raw, delimiters, decoder))
        {
            switch (token.Kind)
            {
                case Hl7TextTokenKind.Text:
                    sb.Append(WebUtility.HtmlEncode(token.Value));
                    break;
                case Hl7TextTokenKind.LineBreak:
                    for (var n = LineBreakCount(token.Value); n > 0; n--)
                    {
                        sb.Append("<br/>");
                    }

                    break;
                case Hl7TextTokenKind.HighlightOn when !highlighted:
                    sb.Append("<strong>");
                    highlighted = true;
                    break;
                case Hl7TextTokenKind.HighlightOff when highlighted:
                    sb.Append("</strong>");
                    highlighted = false;
                    break;
                default:
                    break;
            }
        }

        if (highlighted)
        {
            sb.Append("</strong>");
        }

        return sb.ToString();
    }

    /// <summary>True when <paramref name="raw"/> contains a field, component, repetition or sub-component separator.</summary>
    public static bool ContainsStructuralDelimiters(ReadOnlySpan<char> raw, EncodingCharacters delimiters)
    {
        Span<char> d = [delimiters.Field, delimiters.Component, delimiters.Repetition, delimiters.SubComponent];
        return raw.IndexOfAny(d) >= 0;
    }

    /// <summary>
    /// Rewrites one escaped leaf value from one set of delimiters to another.
    /// Delimiter escapes are decoded and re-escaped for the new delimiters, so the text is unchanged;
    /// other escape sequences keep their content; literal characters that clash with the new delimiters are escaped.
    /// </summary>
    internal static string ConvertDelimiters(ReadOnlySpan<char> raw, EncodingCharacters from, EncodingCharacters to)
    {
        if (raw.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length + 8);
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c == from.Escape)
            {
                var close = raw[(i + 1)..].IndexOf(from.Escape);
                if (close >= 0)
                {
                    // A delimiter escape (\F\, \S\, \T\, \R\, \E\, \P\) stands for the old delimiter character.
                    // Decode it and re-escape for the new delimiters, so the value's text is unchanged.
                    if (close == 1 && DelimiterFor(raw[i + 1], from) is { } literal)
                    {
                        AppendEscapedChar(sb, literal, to);
                        i += close + 2;
                        continue;
                    }

                    // Other escapes (formatting, hex, character set) keep their content.
                    sb.Append(to.Escape).Append(raw.Slice(i + 1, close)).Append(to.Escape);
                    i += close + 2;
                    continue;
                }

                // Unterminated: treat the escape character as literal text.
            }

            AppendEscapedChar(sb, c, to);
            i++;
        }

        return sb.ToString();
    }

    private static char? DelimiterFor(char code, EncodingCharacters d) => code switch
    {
        'F' => d.Field,
        'S' => d.Component,
        'T' => d.SubComponent,
        'R' => d.Repetition,
        'E' => d.Escape,
        'P' => d.Truncation,
        _ => null,
    };

    private static void AppendEscapedChar(StringBuilder sb, char c, EncodingCharacters d)
    {
        var e = d.Escape;
        if (c == d.Field)
        {
            sb.Append(e).Append('F').Append(e);
        }
        else if (c == d.Component)
        {
            sb.Append(e).Append('S').Append(e);
        }
        else if (c == d.SubComponent)
        {
            sb.Append(e).Append('T').Append(e);
        }
        else if (c == d.Repetition)
        {
            sb.Append(e).Append('R').Append(e);
        }
        else if (c == e)
        {
            sb.Append(e).Append('E').Append(e);
        }
        else if (d.Truncation is { } t && c == t)
        {
            sb.Append(e).Append('P').Append(e);
        }
        else
        {
            sb.Append(c);
        }
    }

    private static int FillSpecial(Span<char> buffer, EncodingCharacters d)
    {
        buffer[0] = d.Field;
        buffer[1] = d.Component;
        buffer[2] = d.Repetition;
        buffer[3] = d.Escape;
        buffer[4] = d.SubComponent;
        buffer[5] = '\r';
        buffer[6] = '\n';
        if (d.Truncation is { } t)
        {
            buffer[7] = t;
            return 8;
        }

        return 7;
    }

    private static char? TryMapSingle(ReadOnlySpan<char> seq, EncodingCharacters d)
    {
        if (seq.Length != 1)
        {
            return null;
        }

        return seq[0] switch
        {
            'F' => d.Field,
            'S' => d.Component,
            'T' => d.SubComponent,
            'R' => d.Repetition,
            'E' => d.Escape,
            'P' => d.Truncation ?? '#',
            _ => null,
        };
    }

    private static Hl7TextToken Classify(ReadOnlySpan<char> seq)
    {
        var value = new string(seq);
        if (seq.Length == 1 && seq[0] == 'H')
        {
            return new Hl7TextToken(Hl7TextTokenKind.HighlightOn, value);
        }

        if (seq.Length == 1 && seq[0] == 'N')
        {
            return new Hl7TextToken(Hl7TextTokenKind.HighlightOff, value);
        }

        if (seq.StartsWith(".br", StringComparison.Ordinal) || seq.StartsWith(".sp", StringComparison.Ordinal))
        {
            return new Hl7TextToken(Hl7TextTokenKind.LineBreak, value);
        }

        if (seq[0] == '.')
        {
            return new Hl7TextToken(Hl7TextTokenKind.Formatting, value);
        }

        if (seq[0] is 'C' or 'M')
        {
            return new Hl7TextToken(Hl7TextTokenKind.CharacterSet, value);
        }

        return new Hl7TextToken(Hl7TextTokenKind.Verbatim, value);
    }

    private static int LineBreakCount(string command)
    {
        // ".br" is one break; ".sp n" is n breaks (default 1).
        if (!command.StartsWith(".sp", StringComparison.Ordinal))
        {
            return 1;
        }

        var arg = command.AsSpan(3).Trim();
        if (arg.Length > 0 && arg[0] == '+')
        {
            arg = arg[1..];
        }

        return int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? Math.Min(n, MaxFormattingExpansion)
            : 1;
    }

    private static int SkipCount(string command)
    {
        // ".sk n" skips n spaces to the right.
        if (!command.StartsWith(".sk", StringComparison.Ordinal))
        {
            return 0;
        }

        var arg = command.AsSpan(3).Trim();
        if (arg.Length > 0 && arg[0] == '+')
        {
            arg = arg[1..];
        }

        return int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? Math.Min(n, MaxFormattingExpansion)
            : 0;
    }

    private static bool TryDecodeHex(ReadOnlySpan<char> hex, ICharsetEscapeDecoder decoder, out string decoded)
    {
        decoded = string.Empty;
        if (hex.IsEmpty || hex.Length % 2 != 0 || hex.Length > 2048)
        {
            return false;
        }

        Span<byte> bytes = hex.Length <= 512 ? stackalloc byte[hex.Length / 2] : new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(hex.Slice(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
            {
                return false;
            }
        }

        decoded = decoder.Decode(bytes);
        return true;
    }

    private static void Flush(List<Hl7TextToken> tokens, StringBuilder text)
    {
        if (text.Length == 0)
        {
            return;
        }

        tokens.Add(new Hl7TextToken(Hl7TextTokenKind.Text, text.ToString()));
        text.Clear();
    }
}
