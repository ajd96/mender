namespace Mender.Hl7.V2;

/// <summary>
/// The delimiters of a v2 message: MSH-1 (field separator) and MSH-2 (encoding characters).
/// </summary>
/// <param name="Field">Field separator, normally <c>|</c>.</param>
/// <param name="Component">Component separator, normally <c>^</c>.</param>
/// <param name="Repetition">Repetition separator, normally <c>~</c>.</param>
/// <param name="Escape">Escape character, normally <c>\</c>.</param>
/// <param name="SubComponent">Sub-component separator, normally <c>&amp;</c>.</param>
/// <param name="Truncation">Truncation character (v2.7 and later), normally <c>#</c>; <c>null</c> when MSH-2 has only four characters.</param>
public readonly record struct EncodingCharacters(
    char Field,
    char Component,
    char Repetition,
    char Escape,
    char SubComponent,
    char? Truncation = null)
{
    /// <summary>The standard delimiters <c>|^~\&amp;</c>.</summary>
    public static EncodingCharacters Default { get; } = new('|', '^', '~', '\\', '&');

    /// <summary>The standard v2.7+ delimiters <c>|^~\&amp;#</c>.</summary>
    public static EncodingCharacters DefaultWithTruncation { get; } = new('|', '^', '~', '\\', '&', '#');

    /// <summary>The MSH-2 text, e.g. <c>^~\&amp;</c>.</summary>
    public string Msh2 => Truncation is { } t
        ? string.Concat(Component.ToString(), Repetition.ToString(), Escape.ToString(), SubComponent.ToString(), t.ToString())
        : string.Concat(Component.ToString(), Repetition.ToString(), Escape.ToString(), SubComponent.ToString());

    /// <summary>
    /// Reads delimiters from MSH-1 and MSH-2.
    /// </summary>
    /// <param name="fieldSeparator">MSH-1.</param>
    /// <param name="msh2">MSH-2: four characters, or five with a truncation character.</param>
    /// <param name="value">The delimiters.</param>
    /// <param name="error">Why the delimiters are invalid.</param>
    public static bool TryCreate(char fieldSeparator, ReadOnlySpan<char> msh2, out EncodingCharacters value, out string? error)
    {
        value = default;
        if (msh2.Length is < 4 or > 5)
        {
            error = "MSH-2 must contain four or five encoding characters.";
            return false;
        }

        var candidate = new EncodingCharacters(
            fieldSeparator, msh2[0], msh2[1], msh2[2], msh2[3], msh2.Length == 5 ? msh2[4] : null);
        if (!candidate.IsValid(out error))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    /// <summary>Checks that all delimiters are distinct, printable and not letters, digits or spaces.</summary>
    public bool IsValid(out string? error)
    {
        Span<char> all = stackalloc char[6];
        all[0] = Field;
        all[1] = Component;
        all[2] = Repetition;
        all[3] = Escape;
        all[4] = SubComponent;
        var count = 5;
        if (Truncation is { } t)
        {
            all[5] = t;
            count = 6;
        }

        for (var i = 0; i < count; i++)
        {
            var c = all[i];
            if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || char.IsControl(c))
            {
                error = "Delimiters must not be letters, digits, whitespace or control characters.";
                return false;
            }

            for (var j = i + 1; j < count; j++)
            {
                if (all[j] == c)
                {
                    error = "Delimiters must all be different.";
                    return false;
                }
            }
        }

        error = null;
        return true;
    }

    /// <summary>True when <paramref name="c"/> is any of the delimiters.</summary>
    public bool IsDelimiter(char c) =>
        c == Field || c == Component || c == Repetition || c == Escape || c == SubComponent || (Truncation is { } t && c == t);

    /// <summary>Returns <c>|^~\&amp;</c> style text.</summary>
    public override string ToString() => Field + Msh2;
}
