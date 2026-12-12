namespace Mender.Hl7.V2;

/// <summary>
/// Read-only view of a v2 message. <see cref="Hl7Message.Freeze"/> returns one that is safe to share
/// between threads.
/// </summary>
public interface IReadOnlyHl7Message
{
    /// <summary>Version from MSH-12, or <see cref="Hl7Version.Unknown"/>.</summary>
    Hl7Version Version { get; }

    /// <summary>The message delimiters (MSH-1 and MSH-2).</summary>
    EncodingCharacters Delimiters { get; }

    /// <summary>Diagnostics from parsing and from rejected or warned edits.</summary>
    IReadOnlyList<Hl7Diagnostic> Diagnostics { get; }

    /// <summary>The segments, in order.</summary>
    IReadOnlyList<Hl7SegmentHandle> Segments { get; }

    /// <summary>MSH-9 in ER7 form, e.g. <c>ADT^A01^ADT_A01</c>. Contains no PHI.</summary>
    string MessageType { get; }

    /// <summary>MSH-10, the message control ID.</summary>
    string ControlId { get; }

    /// <summary>Reads a value. Returns <see cref="Hl7Value.Missing"/> when the position does not exist.</summary>
    Hl7Value Get(Hl7Path path);

    /// <summary>Reads every value matched by a path with <c>[*]</c> wildcards.</summary>
    IReadOnlyList<Hl7Value> GetAll(Hl7Path path);

    /// <summary>Reads a value from a specific segment, with a path relative to it, e.g. <c>3[2].1</c>.</summary>
    Hl7Value Get(Hl7SegmentHandle segment, string relativePath);

    /// <summary>Writes the message as ER7 text.</summary>
    string ToEr7String(Er7WriteOptions? options = null);

    /// <summary>Returns an editable copy.</summary>
    Hl7Message Clone();
}
