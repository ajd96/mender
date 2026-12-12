namespace Mender.Hl7.V2.Internal;

/// <summary>
/// One segment in a message's segment list. An original segment points at its slice of the
/// shared text; a new segment has <see cref="Start"/> = -1. Edited fields live in <see cref="Overlay"/>.
/// </summary>
internal sealed class SegmentNode
{
    private static long s_nextId;

    private SegmentNode(long id, string segmentId, int start, int length)
    {
        Id = id;
        SegmentId = segmentId;
        Start = start;
        Length = length;
    }

    public long Id { get; }

    public string SegmentId { get; }

    /// <summary>Start of the segment in the shared text, or -1 for a new segment.</summary>
    public int Start { get; }

    /// <summary>Length of the segment text, excluding the terminator.</summary>
    public int Length { get; }

    public bool IsOriginal => Start >= 0;

    /// <summary>Start offsets of each item when the original segment is split by the field separator (lazy index).</summary>
    public int[]? ItemStarts { get; set; }

    /// <summary>Edited fields, keyed by field number.</summary>
    public SortedDictionary<int, FieldNode>? Overlay { get; private set; }

    /// <summary>True when every field must be re-encoded on output (after the delimiters change).</summary>
    public bool ForceRewrite { get; set; }

    public bool IsModified => !IsOriginal || ForceRewrite || Overlay is { Count: > 0 };

    public bool IsMsh => SegmentId == "MSH";

    public static SegmentNode CreateOriginal(string segmentId, int start, int length) =>
        new(Interlocked.Increment(ref s_nextId), segmentId, start, length);

    public static SegmentNode CreateNew(string segmentId) =>
        new(Interlocked.Increment(ref s_nextId), segmentId, -1, 0);

    public SortedDictionary<int, FieldNode> EnsureOverlay() => Overlay ??= new SortedDictionary<int, FieldNode>();

    /// <summary>Deep copy with the same identity (clones and revert keep segment identities).</summary>
    public SegmentNode Clone()
    {
        var copy = new SegmentNode(Id, SegmentId, Start, Length)
        {
            ItemStarts = ItemStarts,
            ForceRewrite = ForceRewrite,
        };

        if (Overlay is not null)
        {
            var overlay = copy.EnsureOverlay();
            foreach (var (k, v) in Overlay)
            {
                overlay[k] = v.Clone();
            }
        }

        return copy;
    }

    /// <summary>Builds the lazy index of field positions for an original segment.</summary>
    public int[] EnsureIndex(ReadOnlySpan<char> segmentText, char fieldSeparator)
    {
        if (ItemStarts is { } existing)
        {
            return existing;
        }

        var count = segmentText.Count(fieldSeparator) + 1;
        var starts = new int[count];
        var n = 1;
        for (var i = 0; i < segmentText.Length && n < count; i++)
        {
            if (segmentText[i] == fieldSeparator)
            {
                starts[n++] = i + 1;
            }
        }

        ItemStarts = starts;
        return starts;
    }
}
