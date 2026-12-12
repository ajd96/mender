namespace Mender.Hl7.V2;

/// <summary>Options for writing ER7 text.</summary>
public sealed class Er7WriteOptions
{
    /// <summary>Default options: <c>\r</c> terminators, last segment terminated as received.</summary>
    public static Er7WriteOptions Default { get; } = new();

    /// <summary>
    /// Segment terminator. HL7 requires a carriage return; other values are for display only.
    /// </summary>
    public string SegmentTerminator { get; init; } = "\r";

    /// <summary>
    /// Whether the last segment is followed by a terminator. <c>null</c> (the default) keeps what was received,
    /// so an unedited message round-trips byte-identical. New messages are always terminated.
    /// </summary>
    public bool? TerminateLastSegment { get; init; }
}
