using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Mender.Hl7.V2;

/// <summary>
/// The address of a value in a v2 message, for example <c>PID-3[2].1.2</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>PID-5[2].1.1</c>: field 5, repetition 2, component 1, sub-component 1. Indexes are 1-based.</item>
/// <item><c>OBX[3]-5</c>: field 5 of the third OBX segment. No occurrence means the first.</item>
/// <item><c>OBX[*]-5</c>, <c>PID-3[*]</c>: every occurrence or repetition. For reads with
/// <see cref="Hl7Message.GetAll(Hl7Path)"/>; on writes, <c>[*]</c> on a repetition replaces the whole field.</item>
/// <item><c>PID-3[+]</c>: append a new repetition (writes only).</item>
/// <item><c>PATIENT_RESULT[1]/ORDER_OBSERVATION[2]/OBX[1]-5</c>: group paths. They need a typed message model
/// and are reported as unsupported on the generic model.</item>
/// </list>
/// MSH-1 is the field separator and MSH-2 the encoding characters, so MSH-3 is the first field after them.
/// </remarks>
public sealed class Hl7Path : IEquatable<Hl7Path>
{
    /// <summary>Marker for "every occurrence" or "every repetition" (<c>[*]</c>).</summary>
    public const int All = -1;

    /// <summary>Marker for "append a new repetition" (<c>[+]</c>).</summary>
    public const int Append = -2;

    /// <summary>Marker for "not specified".</summary>
    public const int Unspecified = 0;

    private string? _text;

    private Hl7Path(
        IReadOnlyList<Hl7PathGroup> groups,
        string segmentId,
        int segmentOccurrence,
        int field,
        int repetition,
        int component,
        int subComponent)
    {
        Groups = groups;
        SegmentId = segmentId;
        SegmentOccurrence = segmentOccurrence;
        Field = field;
        Repetition = repetition;
        Component = component;
        SubComponent = subComponent;
    }

    /// <summary>Group steps before the segment. Empty for ordinary paths.</summary>
    public IReadOnlyList<Hl7PathGroup> Groups { get; }

    /// <summary>The three-character segment ID, e.g. <c>PID</c>.</summary>
    public string SegmentId { get; }

    /// <summary>1-based segment occurrence, <see cref="All"/>, or <see cref="Unspecified"/> (meaning the first).</summary>
    public int SegmentOccurrence { get; }

    /// <summary>1-based field number.</summary>
    public int Field { get; }

    /// <summary>1-based repetition, <see cref="All"/>, <see cref="Append"/> or <see cref="Unspecified"/> (meaning the first).</summary>
    public int Repetition { get; }

    /// <summary>1-based component, or <see cref="Unspecified"/> for the whole repetition.</summary>
    public int Component { get; }

    /// <summary>1-based sub-component, or <see cref="Unspecified"/> for the whole component.</summary>
    public int SubComponent { get; }

    /// <summary>True when the path contains <c>[*]</c> anywhere.</summary>
    public bool HasWildcard => SegmentOccurrence == All || Repetition == All;

    /// <summary>The segment occurrence to use, treating "unspecified" as 1.</summary>
    public int EffectiveSegmentOccurrence => SegmentOccurrence == Unspecified ? 1 : SegmentOccurrence;

    /// <summary>The repetition to use, treating "unspecified" as 1.</summary>
    public int EffectiveRepetition => Repetition == Unspecified ? 1 : Repetition;

    /// <summary>Parses a path. Throws <see cref="FormatException"/> when it is invalid.</summary>
    public static Hl7Path Parse(string path)
    {
        if (!TryParse(path, out var result, out var error))
        {
            throw new FormatException($"Invalid HL7 path: {error}");
        }

        return result;
    }

    /// <summary>Parses a path.</summary>
    public static bool TryParse(string? path, [NotNullWhen(true)] out Hl7Path? result, out string? error)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "The path is empty.";
            return false;
        }

        var s = path.AsSpan().Trim();
        var groups = new List<Hl7PathGroup>();
        int slash;
        while ((slash = s.IndexOf('/')) >= 0)
        {
            var step = s[..slash];
            if (!TryParseNameWithIndex(step, out var name, out var index, out error) || name.Length < 2)
            {
                error ??= "Invalid group step.";
                return false;
            }

            if (index == All)
            {
                error = "[*] is not allowed on a group; group steps take a positive index.";
                return false;
            }

            groups.Add(new Hl7PathGroup(name, index == Unspecified ? 1 : index));
            s = s[(slash + 1)..];
        }

        var dash = s.IndexOf('-');
        if (dash < 0)
        {
            error = "A value path needs a field number, e.g. PID-3.";
            return false;
        }

        if (!TryParseNameWithIndex(s[..dash], out var segmentId, out var occurrence, out error))
        {
            return false;
        }

        if (!IsSegmentId(segmentId))
        {
            error = "The segment ID must be three upper-case letters or digits.";
            return false;
        }

        if (occurrence == Append)
        {
            error = "[+] is not allowed on a segment.";
            return false;
        }

        var rest = s[(dash + 1)..];
        var dot = rest.IndexOf('.');
        var fieldPart = dot < 0 ? rest : rest[..dot];
        var bracket = fieldPart.IndexOf('[');
        var numberPart = bracket < 0 ? fieldPart : fieldPart[..bracket];
        if (!TryParsePositive(numberPart, out var field))
        {
            error = "The field number must be a positive integer.";
            return false;
        }

        var repetition = Unspecified;
        if (bracket >= 0)
        {
            if (!TryParseIndex(fieldPart[bracket..], allowAppend: true, out repetition, out error))
            {
                return false;
            }
        }

        var component = Unspecified;
        var subComponent = Unspecified;
        if (dot >= 0)
        {
            var parts = rest[(dot + 1)..];
            var dot2 = parts.IndexOf('.');
            var compPart = dot2 < 0 ? parts : parts[..dot2];
            if (!TryParsePositive(compPart, out component))
            {
                error = "The component number must be a positive integer.";
                return false;
            }

            if (dot2 >= 0 && !TryParsePositive(parts[(dot2 + 1)..], out subComponent))
            {
                error = "The sub-component number must be a positive integer.";
                return false;
            }
        }

        if (segmentId == "MSH" && field <= 2 && (repetition != Unspecified || component != Unspecified))
        {
            error = "MSH-1 and MSH-2 have no repetitions or components.";
            return false;
        }

        result = new Hl7Path(groups, segmentId, occurrence, field, repetition, component, subComponent);
        error = null;
        return true;
    }

    /// <summary>
    /// Parses a path relative to a segment, e.g. <c>3[2].1</c>, by prefixing the segment ID.
    /// </summary>
    public static Hl7Path ParseRelative(string segmentId, string relativePath) => Parse(segmentId + "-" + relativePath);

    /// <summary>Creates a path from its parts.</summary>
    public static Hl7Path Create(string segmentId, int field, int repetition = Unspecified, int component = Unspecified, int subComponent = Unspecified, int segmentOccurrence = Unspecified)
    {
        if (!IsSegmentId(segmentId))
        {
            throw new ArgumentException("The segment ID must be three upper-case letters or digits.", nameof(segmentId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(field, 1);
        return new Hl7Path(Array.Empty<Hl7PathGroup>(), segmentId, segmentOccurrence, field, repetition, component, subComponent);
    }

    /// <summary>Returns a copy of this path pointing at a specific segment occurrence.</summary>
    public Hl7Path WithSegmentOccurrence(int occurrence) =>
        new(Groups, SegmentId, occurrence, Field, Repetition, Component, SubComponent);

    /// <summary>Returns a copy of this path pointing at a specific repetition.</summary>
    public Hl7Path WithRepetition(int repetition) =>
        new(Groups, SegmentId, SegmentOccurrence, Field, repetition, Component, SubComponent);

    /// <summary>Converts text to a path. Throws <see cref="FormatException"/> when it is invalid.</summary>
    public static implicit operator Hl7Path(string path) => Parse(path);

    /// <summary>True when <paramref name="id"/> is a valid segment ID.</summary>
    public static bool IsSegmentId(ReadOnlySpan<char> id)
    {
        if (id.Length != 3)
        {
            return false;
        }

        foreach (var c in id)
        {
            if (!(c is >= 'A' and <= 'Z' || c is >= '0' and <= '9'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Formats the path, e.g. <c>PID[2]-3[1].4</c>.</summary>
    public override string ToString() => _text ??= Format();

    private string Format()
    {
        var sb = new StringBuilder();
        foreach (var g in Groups)
        {
            sb.Append(g.Name).Append('[').Append(g.Occurrence.ToString(CultureInfo.InvariantCulture)).Append("]/");
        }

        sb.Append(SegmentId);
        AppendIndex(sb, SegmentOccurrence);
        sb.Append('-').Append(Field.ToString(CultureInfo.InvariantCulture));
        AppendIndex(sb, Repetition);
        if (Component != Unspecified)
        {
            sb.Append('.').Append(Component.ToString(CultureInfo.InvariantCulture));
            if (SubComponent != Unspecified)
            {
                sb.Append('.').Append(SubComponent.ToString(CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public bool Equals(Hl7Path? other) => other is not null && string.Equals(ToString(), other.ToString(), StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Hl7Path);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());

    private static void AppendIndex(StringBuilder sb, int index)
    {
        switch (index)
        {
            case Unspecified:
                break;
            case All:
                sb.Append("[*]");
                break;
            case Append:
                sb.Append("[+]");
                break;
            default:
                sb.Append('[').Append(index.ToString(CultureInfo.InvariantCulture)).Append(']');
                break;
        }
    }

    private static bool TryParseNameWithIndex(ReadOnlySpan<char> text, out string name, out int index, out string? error)
    {
        index = Unspecified;
        var bracket = text.IndexOf('[');
        name = new string(bracket < 0 ? text : text[..bracket]);
        if (name.Length == 0)
        {
            error = "A name is missing.";
            return false;
        }

        if (bracket >= 0)
        {
            return TryParseIndex(text[bracket..], allowAppend: false, out index, out error);
        }

        error = null;
        return true;
    }

    private static bool TryParseIndex(ReadOnlySpan<char> text, bool allowAppend, out int index, out string? error)
    {
        index = Unspecified;
        if (text.Length < 3 || text[0] != '[' || text[^1] != ']')
        {
            error = "An index must look like [2], [*] or [+].";
            return false;
        }

        var inner = text[1..^1];
        if (inner is "*")
        {
            index = All;
        }
        else if (inner is "+")
        {
            if (!allowAppend)
            {
                error = "[+] is only allowed on repetitions.";
                return false;
            }

            index = Append;
        }
        else if (!TryParsePositive(inner, out index))
        {
            error = "An index must be a positive integer, * or +.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryParsePositive(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
}

/// <summary>A group step in a path, e.g. <c>ORDER_OBSERVATION[2]</c>.</summary>
/// <param name="Name">Group name.</param>
/// <param name="Occurrence">1-based occurrence.</param>
public readonly record struct Hl7PathGroup(string Name, int Occurrence);
