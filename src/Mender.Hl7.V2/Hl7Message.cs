using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2;

/// <summary>
/// A parsed HL7 v2 message: version-neutral, zero-copy for reads, and editable.
/// </summary>
/// <remarks>
/// <para>
/// The text as received is held read-only. Edits go into an overlay: the first write to a field
/// creates an editable copy of that field only, and inserts, removes and moves change only the
/// segment list. When the message is written out, untouched segments and fields are copied from
/// the original text byte for byte (NF-EDIT-01).
/// </para>
/// <para>
/// A message is edited by one thread at a time. Use <see cref="Freeze"/> for a read-only snapshot
/// that can be shared, and <see cref="Clone"/> for an independent copy. Dispose the message to
/// return its pooled buffer.
/// </para>
/// </remarks>
public sealed partial class Hl7Message : IReadOnlyHl7Message, IDisposable
{
    private readonly SharedText _text;
    private readonly EncodingCharacters _originalDelimiters;
    private readonly Hl7Version _originalVersion;
    private readonly SegmentNode[] _originalSnapshot;
    private readonly bool _originalTerminatesLast;
    private readonly Hl7ParseOptions _parseOptions;
    private List<SegmentNode> _segments;
    private readonly List<Hl7Diagnostic> _diagnostics;
    private readonly List<Hl7Change> _changes = [];
    private bool _structureChanged;
    private bool _frozen;
    private bool _disposed;
    private Hl7Message? _originalHeader;

    internal Hl7Message(
        SharedText text,
        List<SegmentNode> segments,
        EncodingCharacters delimiters,
        Hl7Version version,
        List<Hl7Diagnostic> diagnostics,
        bool terminatesLast,
        Hl7ParseOptions parseOptions)
    {
        _text = text;
        _segments = segments;
        _originalDelimiters = delimiters;
        _originalVersion = version;
        Delimiters = delimiters;
        Version = version;
        _diagnostics = diagnostics;
        _originalTerminatesLast = terminatesLast;
        _parseOptions = parseOptions;
        EditPolicy = parseOptions.EditPolicy;
        ChangeLogOptions = parseOptions.ChangeLogOptions;
        _originalSnapshot = new SegmentNode[segments.Count];
        for (var i = 0; i < segments.Count; i++)
        {
            _originalSnapshot[i] = segments[i].Clone();
        }
    }

    private Hl7Message(Hl7Message source, bool frozen)
    {
        source._text.AddRef();
        _text = source._text;
        _originalDelimiters = source._originalDelimiters;
        _originalVersion = source._originalVersion;
        _originalSnapshot = source._originalSnapshot;
        _originalTerminatesLast = source._originalTerminatesLast;
        _parseOptions = source._parseOptions;
        _segments = new List<SegmentNode>(source._segments.Count);
        foreach (var s in source._segments)
        {
            _segments.Add(s.Clone());
        }

        Delimiters = source.Delimiters;
        Version = source.Version;
        EditPolicy = source.EditPolicy;
        ChangeLogOptions = source.ChangeLogOptions;
        _diagnostics = [.. source._diagnostics];
        _changes = [.. source._changes];
        _structureChanged = source._structureChanged;
        _originalHeader = source._originalHeader;
        _frozen = frozen;
    }

    /// <inheritdoc />
    public Hl7Version Version { get; private set; }

    /// <inheritdoc />
    public EncodingCharacters Delimiters { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<Hl7Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Rules applied to edits. Defaults to <see cref="Hl7ParseOptions.EditPolicy"/>.</summary>
    public EditPolicy EditPolicy { get; set; }

    /// <summary>Change log options. Defaults to <see cref="Hl7ParseOptions.ChangeLogOptions"/>.</summary>
    public ChangeLogOptions ChangeLogOptions { get; set; }

    /// <summary>True when anything has been edited since parsing (or since <see cref="RevertAll"/>).</summary>
    public bool IsModified
    {
        get
        {
            if (_structureChanged || !Delimiters.Equals(_originalDelimiters))
            {
                return true;
            }

            foreach (var s in _segments)
            {
                if (s.IsModified)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True for a snapshot returned by <see cref="Freeze"/>. Frozen messages reject edits.</summary>
    public bool IsFrozen => _frozen;

    /// <summary>Every edit made, in order: path and kind of change, no values unless configured.</summary>
    public IReadOnlyList<Hl7Change> Changes => _changes;

    /// <inheritdoc />
    public IReadOnlyList<Hl7SegmentHandle> Segments
    {
        get
        {
            ThrowIfDisposed();
            var list = new Hl7SegmentHandle[_segments.Count];
            for (var i = 0; i < list.Length; i++)
            {
                list[i] = new Hl7SegmentHandle(_segments[i].Id, _segments[i].SegmentId);
            }

            return list;
        }
    }

    /// <summary>Number of segments.</summary>
    public int SegmentCount => _segments.Count;

    /// <inheritdoc />
    public string MessageType => Get(MshPaths.MessageType).Raw;

    /// <inheritdoc />
    public string ControlId => Get(MshPaths.ControlId).Text;

    /// <summary>
    /// The MSH segment exactly as received, before any edit. The ACK factory reads this so that a handler
    /// editing MSH-3, MSH-4 or MSH-10 never misdirects an acknowledgement.
    /// </summary>
    public IReadOnlyHl7Message OriginalHeader
    {
        get
        {
            ThrowIfDisposed();
            if (_originalHeader is null)
            {
                var msh = _originalSnapshot[0];
                var text = new string(_text.Slice(msh.Start, msh.Length));
                _originalHeader = Hl7V2Parser.ParseInternal(text.AsSpan(), _parseOptions).Value!;
                _originalHeader._frozen = true;
            }

            return _originalHeader;
        }
    }

    /// <inheritdoc />
    public Hl7Value Get(Hl7Path path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        if (path.Groups.Count > 0)
        {
            return Hl7Value.Missing;
        }

        var segment = FindSegment(path.SegmentId, path.SegmentOccurrence == Hl7Path.All ? 1 : path.EffectiveSegmentOccurrence);
        if (segment is null)
        {
            return Hl7Value.Missing;
        }

        var rep = path.Repetition switch
        {
            Hl7Path.All or Hl7Path.Unspecified => 1,
            Hl7Path.Append => -1,
            _ => path.Repetition,
        };

        return rep < 0 ? Hl7Value.Missing : ReadValue(segment, path.Field, rep, path.Component, path.SubComponent);
    }

    /// <inheritdoc />
    public IReadOnlyList<Hl7Value> GetAll(Hl7Path path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfDisposed();
        var result = new List<Hl7Value>();
        if (path.Groups.Count > 0 || path.Repetition == Hl7Path.Append)
        {
            return result;
        }

        foreach (var segment in SelectSegments(path))
        {
            if (path.Repetition == Hl7Path.All)
            {
                var count = RepetitionCount(segment, path.Field);
                for (var r = 1; r <= count; r++)
                {
                    result.Add(ReadValue(segment, path.Field, r, path.Component, path.SubComponent));
                }
            }
            else
            {
                var value = ReadValue(segment, path.Field, path.EffectiveRepetition, path.Component, path.SubComponent);
                if (value.Exists)
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }

    /// <inheritdoc />
    public Hl7Value Get(Hl7SegmentHandle segment, string relativePath)
    {
        var node = Resolve(segment);
        var path = Hl7Path.ParseRelative(node.SegmentId, relativePath);
        var rep = path.Repetition is Hl7Path.All or Hl7Path.Unspecified ? 1 : path.Repetition;
        return rep < 0 ? Hl7Value.Missing : ReadValue(node, path.Field, rep, path.Component, path.SubComponent);
    }

    /// <summary>Gets the state of a value: present, empty or HL7 null.</summary>
    public Hl7ValueState GetState(Hl7Path path) => Get(path).State;

    /// <summary>Finds the handles of every segment with the given ID.</summary>
    public IReadOnlyList<Hl7SegmentHandle> FindSegments(string segmentId)
    {
        ThrowIfDisposed();
        var list = new List<Hl7SegmentHandle>();
        foreach (var s in _segments)
        {
            if (s.SegmentId == segmentId)
            {
                list.Add(new Hl7SegmentHandle(s.Id, s.SegmentId));
            }
        }

        return list;
    }

    /// <summary>Finds the <paramref name="occurrence"/>th (1-based) segment with the given ID.</summary>
    public bool TryGetSegment(string segmentId, int occurrence, out Hl7SegmentHandle handle)
    {
        ThrowIfDisposed();
        var node = FindSegment(segmentId, occurrence);
        handle = node is null ? default : new Hl7SegmentHandle(node.Id, node.SegmentId);
        return node is not null;
    }

    /// <summary>True when the handle refers to a segment in this message.</summary>
    public bool Contains(Hl7SegmentHandle segment)
    {
        foreach (var s in _segments)
        {
            if (s.Id == segment.Id)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns an independent, editable copy. The original text is shared (read-only); edits are copied.
    /// Segment handles from this message also work on the copy.
    /// </summary>
    public Hl7Message Clone()
    {
        ThrowIfDisposed();
        return new Hl7Message(this, frozen: false);
    }

    /// <summary>
    /// Returns a read-only snapshot that is safe to share between threads. Later edits to this message
    /// do not affect the snapshot.
    /// </summary>
    public IReadOnlyHl7Message Freeze()
    {
        ThrowIfDisposed();
        return _frozen ? this : new Hl7Message(this, frozen: true);
    }

    /// <summary>A PHI-free summary, e.g. <c>ADT^A01^ADT_A01 v2.5.1 [12 segments]</c>.</summary>
    public override string ToString() =>
        _disposed ? "Hl7Message (disposed)" : $"{MessageType} v{Version} [{_segments.Count} segments]";

    /// <summary>Returns the pooled text buffer once no clone or snapshot still uses it.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _text.Release();
    }

    internal Hl7ParseOptions ParseOptions => _parseOptions;

    /// <summary>Re-parses a built message so it starts life unmodified, with its own text as the original.</summary>
    internal Hl7Message CommitAsBuilt()
    {
        var text = ToEr7String(new Er7WriteOptions { TerminateLastSegment = true });
        var result = Hl7V2Parser.ParseInternal(text.AsSpan(), _parseOptions);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException("The built message could not be parsed: " + string.Join("; ", result.Diagnostics));
        }

        Dispose();
        var built = result.Value;
        built.EditPolicy = EditPolicy;
        built.ChangeLogOptions = ChangeLogOptions;
        return built;
    }

    private IEnumerable<SegmentNode> SelectSegments(Hl7Path path)
    {
        if (path.SegmentOccurrence == Hl7Path.All)
        {
            var list = new List<SegmentNode>();
            foreach (var s in _segments)
            {
                if (s.SegmentId == path.SegmentId)
                {
                    list.Add(s);
                }
            }

            return list;
        }

        var one = FindSegment(path.SegmentId, path.EffectiveSegmentOccurrence);
        return one is null ? [] : [one];
    }

    private SegmentNode? FindSegment(string segmentId, int occurrence)
    {
        var seen = 0;
        foreach (var s in _segments)
        {
            if (s.SegmentId == segmentId && ++seen == occurrence)
            {
                return s;
            }
        }

        return null;
    }

    private SegmentNode Resolve(Hl7SegmentHandle handle)
    {
        ThrowIfDisposed();
        foreach (var s in _segments)
        {
            if (s.Id == handle.Id)
            {
                return s;
            }
        }

        throw new Hl7StaleReferenceException($"Segment {handle} is not in this message.");
    }

    private Hl7Value ReadValue(SegmentNode segment, int field, int repetition, int component, int subComponent)
    {
        if (segment.IsMsh && field == 1)
        {
            return new Hl7Value(Delimiters.Field.ToString(), Delimiters, exists: true);
        }

        if (segment.IsMsh && field == 2)
        {
            return new Hl7Value(Delimiters.Msh2, Delimiters, exists: true);
        }

        if (segment.Overlay is not null && segment.Overlay.TryGetValue(field, out var node))
        {
            return ReadFromNode(node, repetition, component, subComponent);
        }

        var raw = OriginalFieldRaw(segment, field, out var fieldExists);
        if (!fieldExists)
        {
            return Hl7Value.Missing;
        }

        var selected = RawNav.Select(raw, _originalDelimiters, repetition, component, subComponent, out var exists);
        return exists ? new Hl7Value(new string(selected), Delimiters, exists: true) : Hl7Value.Missing;
    }

    private Hl7Value ReadFromNode(FieldNode node, int repetition, int component, int subComponent)
    {
        if (repetition > node.Reps.Count)
        {
            return Hl7Value.Missing;
        }

        var rep = node.Reps[repetition - 1];
        if (component == Hl7Path.Unspecified)
        {
            return new Hl7Value(rep.ToRaw(Delimiters), Delimiters, exists: true);
        }

        if (component > rep.Comps.Count)
        {
            return Hl7Value.Missing;
        }

        var comp = rep.Comps[component - 1];
        if (subComponent == Hl7Path.Unspecified)
        {
            var sb = new System.Text.StringBuilder();
            comp.Write(sb, Delimiters);
            return new Hl7Value(sb.ToString(), Delimiters, exists: true);
        }

        return subComponent > comp.Subs.Count
            ? Hl7Value.Missing
            : new Hl7Value(comp.Subs[subComponent - 1], Delimiters, exists: true);
    }

    private int RepetitionCount(SegmentNode segment, int field)
    {
        if (segment.IsMsh && field <= 2)
        {
            return 1;
        }

        if (segment.Overlay is not null && segment.Overlay.TryGetValue(field, out var node))
        {
            return node.EffectiveRepetitionCount;
        }

        var raw = OriginalFieldRaw(segment, field, out var exists);
        return !exists || raw.IsEmpty ? 0 : RawNav.Count(raw, _originalDelimiters.Repetition);
    }

    /// <summary>The raw text of a field in an original segment (zero-copy).</summary>
    private ReadOnlySpan<char> OriginalFieldRaw(SegmentNode segment, int field, out bool exists)
    {
        exists = false;
        if (!segment.IsOriginal)
        {
            return ReadOnlySpan<char>.Empty;
        }

        var text = _text.Slice(segment.Start, segment.Length);
        var starts = segment.EnsureIndex(text, _originalDelimiters.Field);
        var item = segment.IsMsh ? field - 1 : field;
        if (item < 1 || item >= starts.Length)
        {
            return ReadOnlySpan<char>.Empty;
        }

        exists = true;
        var start = starts[item];
        var end = item + 1 < starts.Length ? starts[item + 1] - 1 : text.Length;
        return text[start..end];
    }

    /// <summary>Number of fields received in an original segment (MSH counts MSH-1 and MSH-2).</summary>
    private int OriginalFieldCount(SegmentNode segment)
    {
        if (!segment.IsOriginal)
        {
            return segment.IsMsh ? 2 : 0;
        }

        var text = _text.Slice(segment.Start, segment.Length);
        var items = segment.EnsureIndex(text, _originalDelimiters.Field).Length;
        return segment.IsMsh ? items : items - 1;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void ThrowIfFrozen()
    {
        ThrowIfDisposed();
        if (_frozen)
        {
            throw new InvalidOperationException("This message is a frozen snapshot. Call Clone() to get an editable copy.");
        }
    }

    internal static class MshPaths
    {
        public static readonly Hl7Path MessageType = Hl7Path.Create("MSH", 9);
        public static readonly Hl7Path ControlId = Hl7Path.Create("MSH", 10);
        public static readonly Hl7Path VersionId = Hl7Path.Create("MSH", 12, component: 1);
        public static readonly Hl7Path CharacterSet = Hl7Path.Create("MSH", 18);
    }
}
