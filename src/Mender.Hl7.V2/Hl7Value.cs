namespace Mender.Hl7.V2;

/// <summary>The state of a value in a v2 message.</summary>
public enum Hl7ValueState
{
    /// <summary>Nothing between the delimiters: not sent, or "leave unchanged" in an update message.</summary>
    Empty = 0,

    /// <summary>HL7 null (<c>""</c>): the receiver should delete its stored value.</summary>
    Null = 1,

    /// <summary>A value is present.</summary>
    Present = 2,
}

/// <summary>
/// A value read from a message. <see cref="Raw"/> is the ER7 text with escapes;
/// <see cref="Text"/> is the unescaped plain text.
/// </summary>
/// <remarks>
/// <see cref="Text"/> is meant for leaf values (a sub-component, or a component or field without
/// lower-level parts). For a composite, it unescapes escape sequences but leaves the separators in place.
/// <see cref="ToString"/> returns <see cref="Text"/>, so avoid logging values: they may contain PHI.
/// </remarks>
public readonly struct Hl7Value : IEquatable<Hl7Value>
{
    /// <summary>The HL7 null value, two double quotes.</summary>
    public const string NullLiteral = "\"\"";

    private readonly string? _raw;
    private readonly EncodingCharacters _delimiters;

    internal Hl7Value(string raw, EncodingCharacters delimiters, bool exists)
    {
        _raw = raw;
        _delimiters = delimiters;
        Exists = exists;
    }

    /// <summary>True when the addressed position exists in the message (it may still be empty).</summary>
    public bool Exists { get; }

    /// <summary>The ER7 text, with escape sequences.</summary>
    public string Raw => _raw ?? string.Empty;

    /// <summary>Whether the value is present, empty or HL7 null.</summary>
    public Hl7ValueState State => Raw.Length == 0
        ? Hl7ValueState.Empty
        : Raw == NullLiteral ? Hl7ValueState.Null : Hl7ValueState.Present;

    /// <summary>True when <see cref="State"/> is <see cref="Hl7ValueState.Present"/>.</summary>
    public bool HasValue => State == Hl7ValueState.Present;

    /// <summary>
    /// The unescaped plain text. Empty for <see cref="Hl7ValueState.Empty"/> and <see cref="Hl7ValueState.Null"/>.
    /// </summary>
    public string Text => State == Hl7ValueState.Present ? Hl7Escaping.Unescape(Raw, _delimiters) : string.Empty;

    /// <summary>A value that does not exist in the message.</summary>
    public static Hl7Value Missing => default;

    /// <summary>Returns <see cref="Text"/>.</summary>
    public override string ToString() => Text;

    /// <inheritdoc />
    public bool Equals(Hl7Value other) => string.Equals(Raw, other.Raw, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Hl7Value v && Equals(v);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Raw);

#pragma warning disable CS1591
    public static bool operator ==(Hl7Value left, Hl7Value right) => left.Equals(right);
    public static bool operator !=(Hl7Value left, Hl7Value right) => !left.Equals(right);
#pragma warning restore CS1591
}
