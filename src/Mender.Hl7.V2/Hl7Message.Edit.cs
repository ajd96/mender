using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2;

public sealed partial class Hl7Message
{
    // ---------------------------------------------------------------- values

    /// <summary>
    /// Writes a value. With <see cref="EscapeMode.Escape"/> (the default) the value is plain text and is escaped.
    /// With <see cref="EscapeMode.Raw"/> it is ER7 text and may contain lower-level separators.
    /// </summary>
    /// <remarks>
    /// A path without a repetition index writes the first repetition. <c>[+]</c> appends a repetition;
    /// <c>[*]</c> without a component replaces the whole field, and with a component writes that
    /// component in every repetition. Writing past the current end pads with empty positions unless
    /// <see cref="EditPolicy.AutoExpand"/> is off. The literal text <c>""</c> is rejected: use <see cref="SetNull(Hl7Path)"/>.
    /// </remarks>
    public EditResult Set(Hl7Path path, ReadOnlySpan<char> value, EscapeMode mode = EscapeMode.Escape)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfFrozen();
        if (!TryResolveWriteTarget(path, out var segment, out var failure))
        {
            return Reject(failure);
        }

        return SetCore(segment, path, value, mode);
    }

    /// <summary>Writes a value in a specific segment, with a path relative to it, e.g. <c>3[2].1</c>.</summary>
    public EditResult Set(Hl7SegmentHandle segment, string relativePath, ReadOnlySpan<char> value, EscapeMode mode = EscapeMode.Escape)
    {
        ThrowIfFrozen();
        var node = Resolve(segment);
        var path = Hl7Path.ParseRelative(node.SegmentId, relativePath);
        return SetCore(node, path, value, mode);
    }

    /// <summary>Writes HL7 null (<c>""</c>): tells the receiver to delete its stored value.</summary>
    public EditResult SetNull(Hl7Path path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfFrozen();
        return TryResolveWriteTarget(path, out var segment, out var failure)
            ? WriteInSegment(segment, path, Hl7Value.NullLiteral, structured: false, Hl7ChangeKind.Null, default)
            : Reject(failure);
    }

    /// <summary>Writes HL7 null in a specific segment.</summary>
    public EditResult SetNull(Hl7SegmentHandle segment, string relativePath)
    {
        ThrowIfFrozen();
        var node = Resolve(segment);
        return WriteInSegment(node, Hl7Path.ParseRelative(node.SegmentId, relativePath), Hl7Value.NullLiteral, false, Hl7ChangeKind.Null, default);
    }

    /// <summary>Empties a position: nothing is sent, which in an update message means "leave unchanged".</summary>
    public EditResult Clear(Hl7Path path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfFrozen();
        return TryResolveWriteTarget(path, out var segment, out var failure)
            ? WriteInSegment(segment, path, string.Empty, structured: false, Hl7ChangeKind.Clear, default)
            : Reject(failure);
    }

    /// <summary>Empties a position in a specific segment.</summary>
    public EditResult Clear(Hl7SegmentHandle segment, string relativePath)
    {
        ThrowIfFrozen();
        var node = Resolve(segment);
        return WriteInSegment(node, Hl7Path.ParseRelative(node.SegmentId, relativePath), string.Empty, false, Hl7ChangeKind.Clear, default);
    }

    // ---------------------------------------------------------------- repetitions

    /// <summary>
    /// Appends an empty repetition to a field and returns its 1-based index. An empty field has no
    /// repetitions, so the first call returns 1. Returns 0 when rejected (see <see cref="Diagnostics"/>).
    /// </summary>
    public int AppendRepetition(Hl7Path field)
    {
        ArgumentNullException.ThrowIfNull(field);
        ThrowIfFrozen();
        if (!TryResolveFieldTarget(field, out var segment, out var failure))
        {
            Reject(failure);
            return 0;
        }

        var work = WorkingCopy(segment, field.Field);
        var count = work.EffectiveRepetitionCount;
        if (count == 0)
        {
            return 1;
        }

        if (count + 1 > _parseOptions.Limits.MaxRepetitionsPerField)
        {
            Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.TooManyRepetitions, "The field would exceed the repetition limit.", field.ToString()));
            return 0;
        }

        work.Reps.Add(RepetitionNode.NewEmpty());
        Commit(segment, field.Field, work, Hl7ChangeKind.AppendRepetition, field.ToString(), default);
        return count + 1;
    }

    /// <summary>Inserts an empty repetition at a 1-based index (from 1 to count + 1).</summary>
    public EditResult InsertRepetition(Hl7Path field, int index)
    {
        ArgumentNullException.ThrowIfNull(field);
        ThrowIfFrozen();
        if (!TryResolveFieldTarget(field, out var segment, out var failure))
        {
            return Reject(failure);
        }

        var work = WorkingCopy(segment, field.Field);
        var count = work.EffectiveRepetitionCount;
        if (index < 1 || index > count + 1)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.RepetitionOutOfRange, "The repetition index is out of range.", field.ToString()));
        }

        if (count == 0)
        {
            return EditResult.Ok;
        }

        if (count + 1 > _parseOptions.Limits.MaxRepetitionsPerField)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.TooManyRepetitions, "The field would exceed the repetition limit.", field.ToString()));
        }

        work.Reps.Insert(index - 1, RepetitionNode.NewEmpty());
        Commit(segment, field.Field, work, Hl7ChangeKind.InsertRepetition, field.ToString(), default);
        return EditResult.Ok;
    }

    /// <summary>Removes the repetition at a 1-based index. Removing the only repetition empties the field.</summary>
    public EditResult RemoveRepetition(Hl7Path field, int index)
    {
        ArgumentNullException.ThrowIfNull(field);
        ThrowIfFrozen();
        if (!TryResolveFieldTarget(field, out var segment, out var failure))
        {
            return Reject(failure);
        }

        var work = WorkingCopy(segment, field.Field);
        var count = work.EffectiveRepetitionCount;
        if (index < 1 || index > count)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.RepetitionOutOfRange, "The repetition index is out of range.", field.ToString()));
        }

        if (count == 1)
        {
            work.ReplaceRepetitions([RepetitionNode.NewEmpty()]);
        }
        else
        {
            work.Reps.RemoveAt(index - 1);
        }

        Commit(segment, field.Field, work, Hl7ChangeKind.RemoveRepetition, field.ToString(), default);
        return EditResult.Ok;
    }

    // ---------------------------------------------------------------- segments

    /// <summary>
    /// Adds a segment. On the generic model it is appended at the end; typed message models (M2)
    /// place it by the structure's group rules.
    /// </summary>
    public Hl7SegmentEditor AddSegment(string segmentId)
    {
        ThrowIfFrozen();
        ValidateNewSegmentId(segmentId);
        var node = SegmentNode.CreateNew(segmentId);
        _segments.Add(node);
        StructureChanged(Hl7ChangeKind.InsertSegment, segmentId);
        return new Hl7SegmentEditor(this, new Hl7SegmentHandle(node.Id, node.SegmentId));
    }

    /// <summary>Inserts a segment after <paramref name="anchor"/>.</summary>
    public Hl7SegmentEditor InsertSegmentAfter(Hl7SegmentHandle anchor, string segmentId)
    {
        ThrowIfFrozen();
        ValidateNewSegmentId(segmentId);
        var index = _segments.IndexOf(Resolve(anchor));
        var node = SegmentNode.CreateNew(segmentId);
        _segments.Insert(index + 1, node);
        StructureChanged(Hl7ChangeKind.InsertSegment, segmentId);
        return new Hl7SegmentEditor(this, new Hl7SegmentHandle(node.Id, node.SegmentId));
    }

    /// <summary>Inserts a segment before <paramref name="anchor"/>. Nothing can be inserted before MSH.</summary>
    public Hl7SegmentEditor InsertSegmentBefore(Hl7SegmentHandle anchor, string segmentId)
    {
        ThrowIfFrozen();
        ValidateNewSegmentId(segmentId);
        var index = _segments.IndexOf(Resolve(anchor));
        if (index == 0)
        {
            throw new InvalidOperationException("MSH must stay the first segment; nothing can be inserted before it.");
        }

        var node = SegmentNode.CreateNew(segmentId);
        _segments.Insert(index, node);
        StructureChanged(Hl7ChangeKind.InsertSegment, segmentId);
        return new Hl7SegmentEditor(this, new Hl7SegmentHandle(node.Id, node.SegmentId));
    }

    /// <summary>Moves a segment so it follows <paramref name="after"/>. MSH cannot be moved.</summary>
    public EditResult MoveSegment(Hl7SegmentHandle segment, Hl7SegmentHandle after)
    {
        ThrowIfFrozen();
        var node = Resolve(segment);
        var target = Resolve(after);
        if (node.IsMsh && ReferenceEquals(node, _segments[0]))
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.MshNotMovable, "MSH cannot be moved.", node.SegmentId));
        }

        if (ReferenceEquals(node, target))
        {
            return EditResult.Ok;
        }

        _segments.Remove(node);
        _segments.Insert(_segments.IndexOf(target) + 1, node);
        StructureChanged(Hl7ChangeKind.MoveSegment, node.SegmentId);
        return EditResult.Ok;
    }

    /// <summary>Removes a segment. MSH cannot be removed.</summary>
    public EditResult RemoveSegment(Hl7SegmentHandle segment)
    {
        ThrowIfFrozen();
        var node = Resolve(segment);
        if (ReferenceEquals(node, _segments[0]))
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.MshNotMovable, "MSH cannot be removed.", node.SegmentId));
        }

        _segments.Remove(node);
        StructureChanged(Hl7ChangeKind.RemoveSegment, node.SegmentId);
        return EditResult.Ok;
    }

    /// <summary>Removes every segment with the given ID (for example every <c>ZPI</c>) and returns how many were removed.</summary>
    public int RemoveSegments(string segmentId)
    {
        ThrowIfFrozen();
        if (segmentId == "MSH")
        {
            return 0;
        }

        var removed = _segments.RemoveAll(s => s.SegmentId == segmentId);
        for (var i = 0; i < removed; i++)
        {
            StructureChanged(Hl7ChangeKind.RemoveSegment, segmentId);
        }

        return removed;
    }

    // ---------------------------------------------------------------- whole message

    /// <summary>
    /// Changes the delimiters (MSH-1 and MSH-2). Every value is re-escaped for the new delimiters on output;
    /// every value keeps its text.
    /// </summary>
    public EditResult ChangeEncodingCharacters(EncodingCharacters delimiters)
    {
        ThrowIfFrozen();
        if (!delimiters.IsValid(out var error))
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.InvalidEncodingCharacters, error ?? "Invalid delimiters.", "MSH-2"));
        }

        if (delimiters.Equals(Delimiters))
        {
            return EditResult.Ok;
        }

        var old = Delimiters;
        foreach (var segment in _segments)
        {
            var count = OriginalFieldCount(segment);
            var first = segment.IsMsh ? 3 : 1;
            var overlay = segment.EnsureOverlay();
            for (var f = first; f <= count; f++)
            {
                if (!overlay.ContainsKey(f))
                {
                    overlay[f] = MaterializeOriginal(segment, f);
                }
            }

            foreach (var (_, node) in overlay)
            {
                node.ConvertDelimiters(old, delimiters);
            }

            segment.ForceRewrite = true;
        }

        Delimiters = delimiters;
        Record(Hl7ChangeKind.ChangeEncodingCharacters, "MSH-2", default);
        return EditResult.Ok;
    }

    /// <summary>
    /// Sets MSH-12 and the declared <see cref="Version"/>. Content is not converted; typed views re-bind to the new version.
    /// </summary>
    public EditResult ChangeVersion(Hl7Version version)
    {
        ThrowIfFrozen();
        var msh = _segments[0];
        var result = WriteInSegment(
            msh,
            MshPaths.VersionId,
            Hl7Escaping.Escape(version.Value, Delimiters),
            structured: false,
            Hl7ChangeKind.ChangeVersion,
            default);
        if (result.Succeeded)
        {
            Version = version;
        }

        return result;
    }

    /// <summary>Discards every edit and returns the message to its state as parsed.</summary>
    public void RevertAll()
    {
        ThrowIfFrozen();
        var segments = new List<SegmentNode>(_originalSnapshot.Length);
        foreach (var s in _originalSnapshot)
        {
            segments.Add(s.Clone());
        }

        _segments = segments;
        Delimiters = _originalDelimiters;
        Version = _originalVersion;
        _changes.Clear();
        _structureChanged = false;
    }

    /// <summary>
    /// Captures the current edit state, so that later edits can be undone with <see cref="RestoreCheckpoint"/>.
    /// Transforms use this to make a run atomic: a rejected step returns the message to its state before the run.
    /// </summary>
    /// <remarks>The cost grows with the number of edited fields, not the size of the message.</remarks>
    public Hl7EditCheckpoint CreateCheckpoint()
    {
        ThrowIfDisposed();
        var segments = new SegmentNode[_segments.Count];
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = _segments[i].Clone();
        }

        return new Hl7EditCheckpoint(this, segments, Delimiters, Version, _changes.Count, _diagnostics.Count, _structureChanged);
    }

    /// <summary>
    /// Returns the message to the state captured by <paramref name="checkpoint"/>: values, segments, delimiters,
    /// version, change log and diagnostics. Segment handles taken before the checkpoint work again.
    /// </summary>
    /// <exception cref="ArgumentException">The checkpoint belongs to another message.</exception>
    public void RestoreCheckpoint(Hl7EditCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ThrowIfFrozen();
        if (!ReferenceEquals(checkpoint.Owner, this))
        {
            throw new ArgumentException("The checkpoint was created by another message.", nameof(checkpoint));
        }

        var segments = new List<SegmentNode>(checkpoint.Segments.Length);
        foreach (var s in checkpoint.Segments)
        {
            segments.Add(s.Clone());
        }

        _segments = segments;
        Delimiters = checkpoint.Delimiters;
        Version = checkpoint.Version;
        _structureChanged = checkpoint.StructureChanged;
        if (_changes.Count > checkpoint.ChangeCount)
        {
            _changes.RemoveRange(checkpoint.ChangeCount, _changes.Count - checkpoint.ChangeCount);
        }

        if (_diagnostics.Count > checkpoint.DiagnosticCount)
        {
            _diagnostics.RemoveRange(checkpoint.DiagnosticCount, _diagnostics.Count - checkpoint.DiagnosticCount);
        }
    }

    // ---------------------------------------------------------------- internals

    private EditResult SetCore(SegmentNode segment, Hl7Path path, ReadOnlySpan<char> value, EscapeMode mode)
    {
        if (mode == EscapeMode.Escape && value.SequenceEqual(Hl7Value.NullLiteral.AsSpan()))
        {
            if (EditPolicy.TreatLiteralNullAsSetNull)
            {
                return WriteInSegment(segment, path, Hl7Value.NullLiteral, structured: false, Hl7ChangeKind.Null, default);
            }

            return Reject(Hl7Diagnostic.Error(
                Hl7V2DiagnosticCodes.LiteralNullInSet,
                "The literal text \"\" would delete the receiver's value. Use SetNull to send HL7 null.",
                path.ToString()));
        }

        var raw = mode == EscapeMode.Escape ? Hl7Escaping.Escape(value, Delimiters) : new string(value);
        return WriteInSegment(segment, path, raw, structured: mode == EscapeMode.Raw, Hl7ChangeKind.Set, value);
    }

    private bool TryResolveWriteTarget(Hl7Path path, out SegmentNode segment, out Hl7Diagnostic failure)
    {
        segment = null!;
        failure = null!;
        if (path.Groups.Count > 0)
        {
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.GroupPathUnsupported, "Group paths need a typed message model.", path.ToString());
            return false;
        }

        if (path.SegmentOccurrence == Hl7Path.All)
        {
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.WildcardNotAllowed, "[*] on a segment is only allowed in reads and transforms.", path.ToString());
            return false;
        }

        var found = FindSegment(path.SegmentId, path.EffectiveSegmentOccurrence);
        if (found is null)
        {
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.SegmentNotFound, "The segment does not exist in this message.", path.ToString());
            return false;
        }

        segment = found;
        return true;
    }

    private bool TryResolveFieldTarget(Hl7Path path, out SegmentNode segment, out Hl7Diagnostic failure)
    {
        if (path.Component != Hl7Path.Unspecified || path.Repetition != Hl7Path.Unspecified)
        {
            segment = null!;
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.InvalidTargetLevel, "Give a field path without repetition or component, e.g. PID-3.", path.ToString());
            return false;
        }

        if (path.Field > _parseOptions.Limits.MaxFieldsPerSegment)
        {
            segment = null!;
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.PositionOutOfRange, "The position is past the configured limits.", path.ToString());
            return false;
        }

        if (!TryResolveWriteTarget(path, out segment, out failure))
        {
            return false;
        }

        if (segment.IsMsh && path.Field <= 2)
        {
            failure = Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.DelimiterFieldNotSettable, "MSH-1 and MSH-2 change only through ChangeEncodingCharacters.", path.ToString());
            return false;
        }

        return true;
    }

    private EditResult WriteInSegment(SegmentNode segment, Hl7Path path, string raw, bool structured, Hl7ChangeKind kind, ReadOnlySpan<char> logValue)
    {
        if (segment.IsMsh && path.Field <= 2)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.DelimiterFieldNotSettable, "MSH-1 and MSH-2 change only through ChangeEncodingCharacters.", path.ToString()));
        }

        // Check positions before anything is built: an expanding write to PID-3.9999999 or PID-3[999999]
        // would otherwise allocate every position up to it.
        var limits = _parseOptions.Limits;
        if (path.Field > limits.MaxFieldsPerSegment || path.Component > limits.MaxComponents || path.SubComponent > limits.MaxComponents)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.PositionOutOfRange, "The position is past the configured limits.", path.ToString()));
        }

        if (path.EffectiveRepetition > limits.MaxRepetitionsPerField)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.TooManyRepetitions, "The field would exceed the repetition limit.", path.ToString()));
        }

        // A plain write to one position of a field that is already in the overlay can't fail part-way
        // (expansion checks run before anything changes), so it edits the overlay in place instead of a copy.
        if (!structured && segment.Overlay is not null && segment.Overlay.TryGetValue(path.Field, out var existing)
            && path.Repetition != Hl7Path.All && path.Repetition != Hl7Path.Append)
        {
            var inPlace = ApplyToField(existing, path, raw, structured: false);
            if (!inPlace.Succeeded)
            {
                return Reject(inPlace.Diagnostic!);
            }

            Record(kind, path.ToString(), logValue);
            return inPlace;
        }

        var work = WorkingCopy(segment, path.Field);
        var result = ApplyToField(work, path, raw, structured);
        if (!result.Succeeded)
        {
            return Reject(result.Diagnostic!);
        }

        if (work.Reps.Count > _parseOptions.Limits.MaxRepetitionsPerField)
        {
            return Reject(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.TooManyRepetitions, "The field would exceed the repetition limit.", path.ToString()));
        }

        Commit(segment, path.Field, work, kind, path.ToString(), logValue);
        return result;
    }

    private EditResult ApplyToField(FieldNode field, Hl7Path path, string raw, bool structured)
    {
        var expand = EditPolicy.AutoExpand;
        if (path.Repetition == Hl7Path.All)
        {
            if (path.Component == Hl7Path.Unspecified)
            {
                if (structured)
                {
                    if (raw.Contains(Delimiters.Field, StringComparison.Ordinal))
                    {
                        return InvalidRaw(path);
                    }

                    field.ReplaceRepetitions(FieldNode.FromRaw(raw, Delimiters, original: false).Reps);
                }
                else
                {
                    field.ReplaceRepetitions([new RepetitionNode([ComponentNode.Single(raw)], 0)]);
                }

                return EditResult.Ok;
            }

            var count = Math.Max(field.EffectiveRepetitionCount, 1);
            for (var r = 0; r < count; r++)
            {
                var res = ApplyToRepetition(field.Reps[r], path, raw, structured, expand: true);
                if (!res.Succeeded)
                {
                    return res;
                }
            }

            return EditResult.Ok;
        }

        var append = path.Repetition == Hl7Path.Append;
        var index = append ? field.EffectiveRepetitionCount + 1 : path.EffectiveRepetition;
        if (index > field.Reps.Count && !expand && !append)
        {
            return ExpansionDisabled(path);
        }

        while (field.Reps.Count < index)
        {
            field.Reps.Add(RepetitionNode.NewEmpty());
        }

        return ApplyToRepetition(field.Reps[index - 1], path, raw, structured, expand);
    }

    private EditResult ApplyToRepetition(RepetitionNode rep, Hl7Path path, string raw, bool structured, bool expand)
    {
        var d = Delimiters;
        if (path.Component == Hl7Path.Unspecified)
        {
            if (structured)
            {
                if (raw.Contains(d.Field, StringComparison.Ordinal) || raw.Contains(d.Repetition, StringComparison.Ordinal))
                {
                    return InvalidRaw(path);
                }

                rep.ReplaceComponents(RepetitionNode.FromRaw(raw, d, original: false).Comps);
            }
            else
            {
                rep.ReplaceComponents([ComponentNode.Single(raw)]);
            }

            return EditResult.Ok;
        }

        if (path.Component > rep.Comps.Count && !expand)
        {
            return ExpansionDisabled(path);
        }

        while (rep.Comps.Count < path.Component)
        {
            rep.Comps.Add(ComponentNode.NewEmpty());
        }

        var comp = rep.Comps[path.Component - 1];
        if (path.SubComponent == Hl7Path.Unspecified)
        {
            if (structured)
            {
                if (raw.Contains(d.Field, StringComparison.Ordinal) || raw.Contains(d.Repetition, StringComparison.Ordinal) || raw.Contains(d.Component, StringComparison.Ordinal))
                {
                    return InvalidRaw(path);
                }

                comp.ReplaceSubs(RawNav.Split(raw, d.SubComponent));
            }
            else
            {
                comp.ReplaceSubs([raw]);
            }

            return EditResult.Ok;
        }

        if (structured && Hl7Escaping.ContainsStructuralDelimiters(raw, d))
        {
            return InvalidRaw(path);
        }

        if (path.SubComponent > comp.Subs.Count && !expand)
        {
            return ExpansionDisabled(path);
        }

        while (comp.Subs.Count < path.SubComponent)
        {
            comp.Subs.Add(string.Empty);
        }

        comp.Subs[path.SubComponent - 1] = raw;
        return EditResult.Ok;
    }

    private FieldNode WorkingCopy(SegmentNode segment, int field) =>
        segment.Overlay is not null && segment.Overlay.TryGetValue(field, out var existing)
            ? existing.Clone()
            : MaterializeOriginal(segment, field);

    private FieldNode MaterializeOriginal(SegmentNode segment, int field)
    {
        var raw = OriginalFieldRaw(segment, field, out var exists);
        return exists ? FieldNode.FromRaw(raw, _originalDelimiters, original: true) : FieldNode.NewEmpty();
    }

    private void Commit(SegmentNode segment, int field, FieldNode work, Hl7ChangeKind kind, string path, ReadOnlySpan<char> logValue)
    {
        segment.EnsureOverlay()[field] = work;
        Record(kind, path, logValue);
    }

    private void StructureChanged(Hl7ChangeKind kind, string segmentId)
    {
        _structureChanged = true;
        Record(kind, segmentId, default);
    }

    private void Record(Hl7ChangeKind kind, string path, ReadOnlySpan<char> value)
    {
        var options = ChangeLogOptions;
        var redacted = options.CaptureValues && !value.IsEmpty ? options.Redactor.Redact(value, path) : null;
        _changes.Add(new Hl7Change(kind, path, options.Step, redacted));
        Hl7Telemetry.EditChanges.Add(1, new KeyValuePair<string, object?>("hl7.edit.kind", kind.ToString()));
    }

    private EditResult Reject(Hl7Diagnostic diagnostic)
    {
        _diagnostics.Add(diagnostic);
        return EditResult.Fail(diagnostic);
    }

    private static EditResult InvalidRaw(Hl7Path path) =>
        EditResult.Fail(Hl7Diagnostic.Error(
            Hl7V2DiagnosticCodes.RawValueInvalidAtLevel,
            "The raw value contains separators that are not allowed at this level of the path.",
            path.ToString()));

    private static EditResult ExpansionDisabled(Hl7Path path) =>
        EditResult.Fail(Hl7Diagnostic.Error(
            Hl7V2DiagnosticCodes.AutoExpansionDisabled,
            "The position does not exist and auto-expansion is off.",
            path.ToString()));

    private static void ValidateNewSegmentId(string segmentId)
    {
        if (!Hl7Path.IsSegmentId(segmentId))
        {
            throw new ArgumentException("A segment ID is three upper-case letters or digits.", nameof(segmentId));
        }

        if (segmentId == "MSH")
        {
            throw new ArgumentException("A message has exactly one MSH segment.", nameof(segmentId));
        }
    }
}
