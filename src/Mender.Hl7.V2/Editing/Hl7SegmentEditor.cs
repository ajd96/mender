namespace Mender.Hl7.V2;

/// <summary>
/// Fluent editing of one segment, with paths relative to it: <c>"3"</c>, <c>"3.2"</c>, <c>"3[2].1.1"</c>.
/// </summary>
/// <example>
/// <code>
/// msg.InsertSegmentAfter(pid, "ZPI")
///    .Set("1", "A")
///    .Set("3.2", "LOCAL");
/// </code>
/// </example>
/// <remarks>
/// The fluent methods add any rejection to <see cref="Hl7Message.Diagnostics"/> and carry on.
/// Use the <c>Try</c> methods to get each <see cref="EditResult"/>.
/// </remarks>
public readonly struct Hl7SegmentEditor
{
    private readonly Hl7Message _message;

    internal Hl7SegmentEditor(Hl7Message message, Hl7SegmentHandle handle)
    {
        _message = message;
        Handle = handle;
    }

    /// <summary>The segment being edited.</summary>
    public Hl7SegmentHandle Handle { get; }

    /// <summary>Writes a value and returns the editor.</summary>
    public Hl7SegmentEditor Set(string relativePath, ReadOnlySpan<char> value, EscapeMode mode = EscapeMode.Escape)
    {
        _ = _message.Set(Handle, relativePath, value, mode);
        return this;
    }

    /// <summary>Writes HL7 null and returns the editor.</summary>
    public Hl7SegmentEditor SetNull(string relativePath)
    {
        _ = _message.SetNull(Handle, relativePath);
        return this;
    }

    /// <summary>Empties a position and returns the editor.</summary>
    public Hl7SegmentEditor Clear(string relativePath)
    {
        _ = _message.Clear(Handle, relativePath);
        return this;
    }

    /// <summary>Writes a value and returns the result.</summary>
    public EditResult TrySet(string relativePath, ReadOnlySpan<char> value, EscapeMode mode = EscapeMode.Escape) =>
        _message.Set(Handle, relativePath, value, mode);

    /// <summary>Reads a value from this segment.</summary>
    public Hl7Value Get(string relativePath) => _message.Get(Handle, relativePath);
}
