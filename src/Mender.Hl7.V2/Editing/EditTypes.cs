namespace Mender.Hl7.V2;

/// <summary>
/// The outcome of an edit. A failed edit leaves the message unchanged (ADR-016).
/// </summary>
/// <param name="Succeeded">True when the edit was applied.</param>
/// <param name="Diagnostic">Why the edit failed, or a warning about an applied edit.</param>
public readonly record struct EditResult(bool Succeeded, Hl7Diagnostic? Diagnostic)
{
    /// <summary>A successful edit with no diagnostic.</summary>
    public static EditResult Ok { get; } = new(true, null);

    /// <summary>A successful edit with a warning.</summary>
    public static EditResult OkWithWarning(Hl7Diagnostic warning) => new(true, warning);

    /// <summary>A rejected edit.</summary>
    public static EditResult Fail(Hl7Diagnostic diagnostic) => new(false, diagnostic);

    /// <summary>Throws <see cref="InvalidOperationException"/> when the edit failed. Useful in tests and builders.</summary>
    public EditResult EnsureSucceeded()
    {
        if (!Succeeded)
        {
            throw new InvalidOperationException(Diagnostic?.ToString() ?? "The edit failed.");
        }

        return this;
    }
}

/// <summary>
/// Rules applied to every edit. M1 covers the checks that need no specification metadata;
/// version-aware checks (field definitions, lengths, data types, tables) arrive with the Spec IR in M2.
/// </summary>
public sealed class EditPolicy
{
    /// <summary>The default: auto-expansion on, literal <c>""</c> rejected in <c>Set</c>.</summary>
    public static EditPolicy Lenient { get; } = new();

    /// <summary>Strict: auto-expansion off, literal <c>""</c> rejected.</summary>
    public static EditPolicy Strict { get; } = new() { AutoExpand = false };

    /// <summary>
    /// When true (the default), writing past the current end of a field, repetition or component
    /// pads with empty positions. When false such writes are rejected.
    /// </summary>
    public bool AutoExpand { get; init; } = true;

    /// <summary>
    /// When false (the default), passing the literal text <c>""</c> to <c>Set</c> is rejected with
    /// <c>HL7V2-EDIT-0003</c>, so values can't be deleted downstream by accident. Use <c>SetNull</c>.
    /// When true, it is treated as <c>SetNull</c>.
    /// </summary>
    public bool TreatLiteralNullAsSetNull { get; init; }
}

/// <summary>Kinds of change recorded in the change log.</summary>
public enum Hl7ChangeKind
{
#pragma warning disable CS1591
    Set,
    Clear,
    Null,
    AppendRepetition,
    InsertRepetition,
    RemoveRepetition,
    InsertSegment,
    RemoveSegment,
    MoveSegment,
    ChangeEncodingCharacters,
    ChangeVersion,
#pragma warning restore CS1591
}

/// <summary>
/// One entry in a message's change log. Holds the path and kind of change; values are recorded only
/// when <see cref="Hl7Message.ChangeLogOptions"/> asks for them, and then only in redacted form.
/// </summary>
/// <param name="Kind">Kind of change.</param>
/// <param name="Path">Path or segment that changed (no values).</param>
/// <param name="Step">Transform step that made the change, if any.</param>
/// <param name="RedactedValue">The new value after redaction, when value capture is on.</param>
public sealed record Hl7Change(Hl7ChangeKind Kind, string Path, string? Step = null, string? RedactedValue = null);

/// <summary>Options for the change log.</summary>
public sealed class ChangeLogOptions
{
    /// <summary>Default options: log paths and kinds only.</summary>
    public static ChangeLogOptions Default { get; } = new();

    /// <summary>When true, new values are recorded after passing through <see cref="Redactor"/>. Off by default.</summary>
    public bool CaptureValues { get; init; }

    /// <summary>Redactor used when <see cref="CaptureValues"/> is on.</summary>
    public IPhiRedactor Redactor { get; init; } = MaskingPhiRedactor.Instance;

    /// <summary>Name of the step making changes, recorded on each entry. Transforms set this.</summary>
    public string? Step { get; init; }
}

/// <summary>
/// A reference to one segment in a message. Handles survive inserts, removes and moves of other
/// segments (ADR-017). Using a handle whose segment was removed throws <see cref="Hl7StaleReferenceException"/>.
/// </summary>
/// <param name="Id">Unique segment identity. Clones keep the same identities.</param>
/// <param name="SegmentId">Segment ID, e.g. <c>PID</c>.</param>
public readonly record struct Hl7SegmentHandle(long Id, string SegmentId)
{
    /// <summary>Returns the segment ID and identity.</summary>
    public override string ToString() => $"{SegmentId}#{Id}";
}

/// <summary>
/// Thrown when a segment handle refers to a segment that was removed or belongs to another message.
/// This is API misuse, one of the few cases where the library throws.
/// </summary>
public sealed class Hl7StaleReferenceException : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    public Hl7StaleReferenceException()
        : base("The segment handle refers to a segment that is not in this message.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public Hl7StaleReferenceException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public Hl7StaleReferenceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
