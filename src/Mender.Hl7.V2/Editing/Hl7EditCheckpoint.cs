using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2;

/// <summary>
/// A saved edit state of one <see cref="Hl7Message"/>, created by <see cref="Hl7Message.CreateCheckpoint"/>
/// and restored with <see cref="Hl7Message.RestoreCheckpoint"/>. Holds no reference to values outside the message.
/// </summary>
public sealed class Hl7EditCheckpoint
{
    internal Hl7EditCheckpoint(
        Hl7Message owner,
        SegmentNode[] segments,
        EncodingCharacters delimiters,
        Hl7Version version,
        int changeCount,
        int diagnosticCount,
        bool structureChanged)
    {
        Owner = owner;
        Segments = segments;
        Delimiters = delimiters;
        Version = version;
        ChangeCount = changeCount;
        DiagnosticCount = diagnosticCount;
        StructureChanged = structureChanged;
    }

    internal Hl7Message Owner { get; }

    internal SegmentNode[] Segments { get; }

    internal EncodingCharacters Delimiters { get; }

    internal Hl7Version Version { get; }

    internal int ChangeCount { get; }

    internal int DiagnosticCount { get; }

    internal bool StructureChanged { get; }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() => $"Hl7EditCheckpoint [{Segments.Length} segments, {ChangeCount} changes]";
}
