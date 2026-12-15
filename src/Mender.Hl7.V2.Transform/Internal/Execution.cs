namespace Mender.Hl7.V2.Transform.Internal;

/// <summary>State for one run of a transform on one message.</summary>
internal sealed class ExecutionContext
{
    private readonly TransformBudget _budget;
    private readonly TimeProvider _time;
    private readonly long _started;
    private readonly ChangeLogOptions _baseLog;
    private readonly List<Hl7Diagnostic> _diagnostics = [];
    private long _written;

    public ExecutionContext(Hl7Message message, TransformBudget budget, TimeProvider time, bool strict, CancellationToken cancellationToken)
    {
        Message = message;
        _budget = budget;
        _time = time;
        _started = time.GetTimestamp();
        _baseLog = message.ChangeLogOptions;
        Strict = strict;
        CancellationToken = cancellationToken;
    }

    public Hl7Message Message { get; }

    public bool Strict { get; }

    public CancellationToken CancellationToken { get; }

    public int Operations { get; private set; }

    public bool Failed { get; private set; }

    public IReadOnlyList<Hl7Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Location of the running step, e.g. <c>steps[2].forEach.steps[0]</c>. Never contains values.</summary>
    public string? CurrentLocation { get; private set; }

    public TimeSpan Elapsed => _time.GetElapsedTime(_started);

    /// <summary>Marks the step that is about to run, for diagnostics and the change log.</summary>
    public void Enter(StepNode step)
    {
        CurrentLocation = step.Location;
        Message.ChangeLogOptions = new ChangeLogOptions
        {
            CaptureValues = _baseLog.CaptureValues,
            Redactor = _baseLog.Redactor,
            Step = step.Label,
        };
    }

    /// <summary>Counts one operation against the budget. Returns false (and fails the run) when a budget is exceeded.</summary>
    public bool Tick()
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (++Operations > _budget.MaxOperations)
        {
            return Fail(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.OperationBudgetExceeded,
                "The transform exceeded its operation budget.",
                CurrentLocation));
        }

        if (Elapsed > _budget.MaxDuration)
        {
            return Fail(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.TimeBudgetExceeded,
                "The transform exceeded its time budget.",
                CurrentLocation));
        }

        return true;
    }

    /// <summary>Characters this run may still write before it exceeds its output budget.</summary>
    public long RemainingWrite => _budget.MaxWrittenCharacters - _written;

    /// <summary>Counts characters about to be written. Returns false (and fails the run) past the output budget.</summary>
    public bool ChargeWrite(int characters)
    {
        _written += characters;
        return _written <= _budget.MaxWrittenCharacters || FailOutputBudget();
    }

    public bool FailOutputBudget() =>
        Fail(Hl7Diagnostic.Error(
            TransformDiagnosticCodes.OutputBudgetExceeded,
            "The transform exceeded its output budget.",
            CurrentLocation));

    public bool Fail(Hl7Diagnostic diagnostic)
    {
        _diagnostics.Add(diagnostic);
        Failed = true;
        return false;
    }

    /// <summary>Fails the run because an edit was rejected, keeping the edit's own diagnostic.</summary>
    public bool Reject(EditResult result, string code = TransformDiagnosticCodes.StepRejected, string message = "An edit made by this step was rejected.")
    {
        if (result.Diagnostic is { } inner)
        {
            _diagnostics.Add(inner);
        }

        return Fail(Hl7Diagnostic.Error(code, message, CurrentLocation));
    }

    public void RestoreLog() => Message.ChangeLogOptions = _baseLog;
}

/// <summary>A compiled step.</summary>
internal abstract class StepNode(string location, string label, Predicate? when)
{
    public string Location { get; } = location;

    public string Label { get; } = label;

    public Predicate? When { get; } = when;

    public bool Run(ExecutionContext context, Scope? scope)
    {
        context.Enter(this);
        return Execute(context, scope);
    }

    protected abstract bool Execute(ExecutionContext context, Scope? scope);

    /// <summary>Evaluates <c>when</c>. Check <see cref="ExecutionContext.Failed"/> when this returns false.</summary>
    protected bool Applies(ExecutionContext context, Scope? scope) => When is null || When.Evaluate(context, scope);

    protected static bool NothingFound(ExecutionContext context) =>
        !context.Strict || context.Fail(Hl7Diagnostic.Error(
            TransformDiagnosticCodes.TargetNotFound,
            "The step found nothing to change, and the transform is strict.",
            context.CurrentLocation));

    protected static Scope Bind(Scope? scope, Target target) =>
        new(scope, target.Segment, target.Field, target.Repetition > 0 ? target.Repetition : 0);
}

internal enum ValueOperation
{
    Set,
    Clear,
    Null,
}

/// <summary><c>set</c>, <c>clear</c> and <c>null</c>.</summary>
internal sealed class ValueStep(string location, string label, Predicate? when, ValueOperation operation, Hl7Path path, string? value, EscapeMode mode)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        var targets = PathResolver.Targets(context.Message, path, scope);
        if (targets.Count == 0)
        {
            return NothingFound(context);
        }

        foreach (var target in targets)
        {
            if (!Applies(context, Bind(scope, target)))
            {
                if (context.Failed)
                {
                    return false;
                }

                continue;
            }

            if (!context.Tick() || (operation == ValueOperation.Set && !context.ChargeWrite(value!.Length)))
            {
                return false;
            }

            var result = operation switch
            {
                ValueOperation.Set => context.Message.Set(target.Segment, target.Relative, value, mode),
                ValueOperation.Clear => context.Message.Clear(target.Segment, target.Relative),
                _ => context.Message.SetNull(target.Segment, target.Relative),
            };

            if (!result.Succeeded)
            {
                return context.Reject(result);
            }
        }

        return true;
    }
}

/// <summary><c>copy</c> and <c>move</c>: copies the ER7 text of one position to others, keeping its state.</summary>
internal sealed class CopyStep(string location, string label, Predicate? when, Hl7Path from, Hl7Path to, bool move)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        var message = context.Message;
        var sources = PathResolver.Targets(message, from, scope);
        var targets = PathResolver.Targets(message, to, scope);
        if (sources.Count == 0 || targets.Count == 0)
        {
            return NothingFound(context);
        }

        var source = sources[0];
        var sourceScope = Bind(scope, source);
        if (!Applies(context, sourceScope))
        {
            return !context.Failed;
        }

        var value = message.Get(source.Segment, source.Relative);
        foreach (var target in targets)
        {
            if (!context.Tick() || !context.ChargeWrite(value.Raw.Length))
            {
                return false;
            }

            var result = value.State switch
            {
                Hl7ValueState.Present => message.Set(target.Segment, target.Relative, value.Raw, EscapeMode.Raw),
                Hl7ValueState.Null => message.SetNull(target.Segment, target.Relative),
                _ => message.Clear(target.Segment, target.Relative),
            };

            if (!result.Succeeded)
            {
                return context.Reject(result);
            }
        }

        if (move && value.State != Hl7ValueState.Empty)
        {
            if (!context.Tick())
            {
                return false;
            }

            var cleared = message.Clear(source.Segment, source.Relative);
            if (!cleared.Succeeded)
            {
                return context.Reject(cleared);
            }
        }

        return true;
    }
}

/// <summary><c>add</c>: inserts a new segment and sets its fields.</summary>
internal sealed class AddSegmentStep(
    string location,
    string label,
    Predicate? when,
    string segmentId,
    SegmentRef? after,
    SegmentRef? before,
    IReadOnlyList<KeyValuePair<string, string>> fields)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        if (!Applies(context, scope))
        {
            return !context.Failed;
        }

        var message = context.Message;
        Hl7SegmentEditor editor;
        if (after is not null || before is not null)
        {
            var anchorRef = after ?? before!.Value;
            var anchors = PathResolver.SelectSegments(message, anchorRef.SegmentId, anchorRef.Occurrence, scope, unindexedMeansAll: false);
            if (anchors.Count == 0)
            {
                return NothingFound(context);
            }

            if (!context.Tick())
            {
                return false;
            }

            editor = after is not null
                ? message.InsertSegmentAfter(anchors[^1], segmentId)
                : message.InsertSegmentBefore(anchors[0], segmentId);
        }
        else
        {
            if (!context.Tick())
            {
                return false;
            }

            editor = message.AddSegment(segmentId);
        }

        foreach (var (relative, value) in fields)
        {
            if (!context.Tick() || !context.ChargeWrite(value.Length))
            {
                return false;
            }

            var result = editor.TrySet(relative, value);
            if (!result.Succeeded)
            {
                return context.Reject(result);
            }
        }

        return true;
    }
}

/// <summary><c>remove</c>: removes segments. An unindexed reference outside a loop removes every occurrence.</summary>
internal sealed class RemoveSegmentStep(string location, string label, Predicate? when, SegmentRef segment)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        var message = context.Message;
        var handles = PathResolver.SelectSegments(message, segment.SegmentId, segment.Occurrence, scope, unindexedMeansAll: true);
        if (handles.Count == 0)
        {
            return NothingFound(context);
        }

        foreach (var handle in handles)
        {
            if (!message.Contains(handle))
            {
                continue;
            }

            if (!Applies(context, new Scope(scope, handle, 0, 0)))
            {
                if (context.Failed)
                {
                    return false;
                }

                continue;
            }

            if (!context.Tick())
            {
                return false;
            }

            var result = message.RemoveSegment(handle);
            if (!result.Succeeded)
            {
                return context.Reject(result);
            }
        }

        return true;
    }
}

/// <summary><c>moveSegment</c>: moves segments after an anchor, keeping their order.</summary>
internal sealed class MoveSegmentStep(string location, string label, Predicate? when, SegmentRef segment, SegmentRef after)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        if (!Applies(context, scope))
        {
            return !context.Failed;
        }

        var message = context.Message;
        var handles = PathResolver.SelectSegments(message, segment.SegmentId, segment.Occurrence, scope, unindexedMeansAll: true);
        var anchors = PathResolver.SelectSegments(message, after.SegmentId, after.Occurrence, scope, unindexedMeansAll: false);
        if (handles.Count == 0 || anchors.Count == 0)
        {
            return NothingFound(context);
        }

        var anchor = anchors[^1];
        foreach (var handle in handles)
        {
            if (handle == anchor)
            {
                continue;
            }

            if (!context.Tick())
            {
                return false;
            }

            var result = message.MoveSegment(handle, anchor);
            if (!result.Succeeded)
            {
                return context.Reject(result);
            }

            anchor = handle;
        }

        return true;
    }
}

/// <summary><c>forEach</c>: runs nested steps once per segment occurrence or field repetition.</summary>
internal sealed class ForEachStep(string location, string label, Predicate? when, SegmentRef? segment, Hl7Path? field, StepNode[] steps)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        var message = context.Message;
        List<Scope> iterations = [];
        if (segment is { } s)
        {
            foreach (var handle in PathResolver.SelectSegments(message, s.SegmentId, s.Occurrence, scope, unindexedMeansAll: true))
            {
                iterations.Add(new Scope(scope, handle, 0, 0));
            }
        }
        else
        {
            foreach (var target in PathResolver.Targets(message, field!, scope))
            {
                iterations.Add(Bind(scope, target));
            }
        }

        foreach (var iteration in iterations)
        {
            if (!message.Contains(iteration.Segment))
            {
                continue;
            }

            context.Enter(this);
            if (!Applies(context, iteration))
            {
                if (context.Failed)
                {
                    return false;
                }

                continue;
            }

            if (!context.Tick())
            {
                return false;
            }

            foreach (var step in steps)
            {
                if (!step.Run(context, iteration))
                {
                    return false;
                }
            }
        }

        return true;
    }
}

/// <summary><c>custom</c>: runs a registered <see cref="ITransformStep"/>.</summary>
internal sealed class CustomStep(string location, string label, Predicate? when, ITransformStep step)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        if (!Applies(context, scope))
        {
            return !context.Failed;
        }

        if (!context.Tick())
        {
            return false;
        }

        var result = step.Execute(context.Message, context.CancellationToken);
        return result.Succeeded || context.Reject(result, TransformDiagnosticCodes.CustomStepFailed, "A custom step reported a failure.");
    }
}

internal enum MissingValueAction
{
    Keep,
    Clear,
    Null,
    Default,
    Reject,
}

/// <summary>
/// The base for steps that rewrite each addressed value's plain text. Empty and HL7-null values are left alone;
/// an unchanged result is not written, so it adds nothing to the change log.
/// </summary>
internal abstract class RewriteStep(string location, string label, Predicate? when, Hl7Path path)
    : StepNode(location, label, when)
{
    protected override bool Execute(ExecutionContext context, Scope? scope)
    {
        var message = context.Message;
        var targets = PathResolver.Targets(message, path, scope);
        if (targets.Count == 0)
        {
            return NothingFound(context);
        }

        foreach (var target in targets)
        {
            if (!Applies(context, Bind(scope, target)))
            {
                if (context.Failed)
                {
                    return false;
                }

                continue;
            }

            var current = message.Get(target.Segment, target.Relative);
            if (current.State != Hl7ValueState.Present)
            {
                continue;
            }

            if (!context.Tick())
            {
                return false;
            }

            if (!Rewrite(context, current.Text, out var replacement, out var action))
            {
                return false;
            }

            EditResult result;
            switch (action)
            {
                case MissingValueAction.Keep:
                    continue;
                case MissingValueAction.Clear:
                    result = message.Clear(target.Segment, target.Relative);
                    break;
                case MissingValueAction.Null:
                    result = message.SetNull(target.Segment, target.Relative);
                    break;
                default:
                    if (string.Equals(replacement, current.Text, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!context.ChargeWrite(replacement!.Length))
                    {
                        return false;
                    }

                    result = replacement.Length == 0
                        ? message.Clear(target.Segment, target.Relative)
                        : message.Set(target.Segment, target.Relative, replacement);
                    break;
            }

            if (!result.Succeeded)
            {
                return context.Reject(result);
            }
        }

        return true;
    }

    /// <summary>
    /// Computes the new text. <paramref name="action"/> is <see cref="MissingValueAction.Default"/> to write
    /// <paramref name="replacement"/>, or another action. Returns false (after failing the run) to reject.
    /// </summary>
    protected abstract bool Rewrite(ExecutionContext context, string text, out string? replacement, out MissingValueAction action);
}

/// <summary><c>map</c>: replaces each value through a lookup table.</summary>
internal sealed class MapStep(
    string location,
    string label,
    Predicate? when,
    Hl7Path path,
    IValueMap table,
    MissingValueAction onMissing,
    string? defaultValue)
    : RewriteStep(location, label, when, path)
{
    protected override bool Rewrite(ExecutionContext context, string text, out string? replacement, out MissingValueAction action)
    {
        if (table.TryGetValue(text, out var mapped))
        {
            replacement = mapped;
            action = MissingValueAction.Default;
            return true;
        }

        replacement = defaultValue;
        action = onMissing;
        if (onMissing == MissingValueAction.Reject)
        {
            return context.Fail(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.ValueNotMapped,
                "A value is not in the step's value map.",
                context.CurrentLocation));
        }

        return true;
    }
}

/// <summary><c>replace</c>: a regular expression replacement within each value's plain text.</summary>
internal sealed class ReplaceStep(string location, string label, Predicate? when, Hl7Path path, System.Text.RegularExpressions.Regex regex, string with)
    : RewriteStep(location, label, when, path)
{
    private readonly int _substitutions = with.AsSpan().Count('$');

    // $_ (whole input), $` (before the match) and $' (after it) are the only substitutions longer than the match.
    private readonly bool _usesInput = with.Contains("$_", StringComparison.Ordinal)
        || with.Contains("$`", StringComparison.Ordinal) || with.Contains("$'", StringComparison.Ordinal);

    protected override bool Rewrite(ExecutionContext context, string text, out string? replacement, out MissingValueAction action)
    {
        action = MissingValueAction.Default;
        try
        {
            // Built match by match so a replacement that multiplies the text fails the output budget
            // instead of growing past what a string can hold.
            var match = regex.Match(text);
            if (!match.Success)
            {
                replacement = text;
                return true;
            }

            // Each substitution adds at most the match (or the whole input for $_, $` and $'), so this bounds
            // one match's expansion before Match.Result builds it.
            var limit = context.RemainingWrite;
            var builder = new System.Text.StringBuilder();
            var last = 0;
            while (match.Success)
            {
                var perMatch = with.Length + ((long)_substitutions * (_usesInput ? text.Length : match.Length));
                if (builder.Length + (long)(match.Index - last) + perMatch > limit)
                {
                    replacement = null;
                    return context.FailOutputBudget();
                }

                builder.Append(text, last, match.Index - last).Append(match.Result(with));
                last = match.Index + match.Length;
                if (builder.Length > limit)
                {
                    replacement = null;
                    return context.FailOutputBudget();
                }

                match = match.NextMatch();
            }

            replacement = builder.Append(text, last, text.Length - last).ToString();
            return true;
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            replacement = null;
            return context.Fail(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.RegexTimeout,
                "A regular expression in a replace step timed out.",
                context.CurrentLocation));
        }
    }
}
