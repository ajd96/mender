namespace Mender.Hl7.V2.Transform;

/// <summary>
/// A compiled transform. Compile one with <see cref="TransformCompiler"/>; it is immutable and safe to share
/// between threads, while each message is changed by one thread at a time.
/// </summary>
public interface ITransform
{
    /// <summary>The transform's name, from the <c>transform</c> property.</summary>
    string Name { get; }

    /// <summary>True when the message's version and type match the transform's <c>appliesTo</c>.</summary>
    bool AppliesTo(IReadOnlyHl7Message message);

    /// <summary>
    /// Runs the transform on <paramref name="message"/>. The run is atomic: if any step is rejected, or a budget
    /// is exceeded, the message returns to its state before the run and the result is
    /// <see cref="TransformOutcome.Rejected"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException">Cancelled; the message was returned to its state before the run.</exception>
    TransformResult Apply(Hl7Message message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports what <see cref="Apply"/> would change (paths and kinds of change, never values)
    /// without modifying <paramref name="message"/>.
    /// </summary>
    TransformResult DryRun(IReadOnlyHl7Message message, CancellationToken cancellationToken = default);
}

/// <summary>
/// A step written in C#, run by a <c>custom</c> step. Register implementations in dependency injection,
/// or pass them to <see cref="TransformCompiler"/>; transform files can only name registered steps (ADR-018).
/// </summary>
public interface ITransformStep
{
    /// <summary>The name used by <c>{ "custom": { "name": ... } }</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Changes the message. Return a failed <see cref="EditResult"/> to reject the transform; the message
    /// is then returned to its state before the transform.
    /// </summary>
    EditResult Execute(Hl7Message message, CancellationToken cancellationToken);
}

/// <summary>How a transform run ended.</summary>
public enum TransformOutcome
{
    /// <summary>Every step ran. The message may or may not have changed; see <see cref="TransformResult.Changes"/>.</summary>
    Applied = 0,

    /// <summary>The message did not match <c>appliesTo</c>; nothing ran.</summary>
    NotApplicable = 1,

    /// <summary>A step was rejected or a budget was exceeded; the message is as it was before the run.</summary>
    Rejected = 2,
}

/// <summary>The result of <see cref="ITransform.Apply"/> or <see cref="ITransform.DryRun"/>. Holds no values.</summary>
public sealed class TransformResult
{
    internal TransformResult(
        string transform,
        TransformOutcome outcome,
        IReadOnlyList<Hl7Change> changes,
        IReadOnlyList<Hl7Diagnostic> diagnostics,
        int operations,
        bool isDryRun)
    {
        Transform = transform;
        Outcome = outcome;
        Changes = changes;
        Diagnostics = diagnostics;
        Operations = operations;
        IsDryRun = isDryRun;
    }

    /// <summary>The transform's name.</summary>
    public string Transform { get; }

    /// <summary>How the run ended.</summary>
    public TransformOutcome Outcome { get; }

    /// <summary>True unless the outcome is <see cref="TransformOutcome.Rejected"/>.</summary>
    public bool Succeeded => Outcome != TransformOutcome.Rejected;

    /// <summary>
    /// The changes made (or, for a dry run, that would be made): path, kind and step. Empty when rejected.
    /// In a dry run these never carry values, even when the message captures values.
    /// </summary>
    public IReadOnlyList<Hl7Change> Changes { get; }

    /// <summary>Why the run was rejected or skipped, plus any warnings. Never contains values.</summary>
    public IReadOnlyList<Hl7Diagnostic> Diagnostics { get; }

    /// <summary>Operations counted against the budget: one per value written, segment changed, loop iteration or custom step.</summary>
    public int Operations { get; }

    /// <summary>True for a result from <see cref="ITransform.DryRun"/>.</summary>
    public bool IsDryRun { get; }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() =>
        $"{Transform}: {Outcome} ({Changes.Count} changes, {Diagnostics.Count} diagnostics{(IsDryRun ? ", dry run" : string.Empty)})";
}

/// <summary>Limits applied to each run of a transform, so a bad rule or message cannot run away.</summary>
public sealed class TransformBudget
{
    /// <summary>The default budget: 10,000 operations and one second per message.</summary>
    public static TransformBudget Default { get; } = new();

    /// <summary>Most operations per message. Default 10,000.</summary>
    public int MaxOperations { get; init; } = 10_000;

    /// <summary>Longest run per message. Default one second.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Most characters one run may write into the message, counted over every value that set, copy, add,
    /// map and replace steps write. Default 4 Mi. A transform definition can't change it.
    /// </summary>
    public int MaxWrittenCharacters { get; init; } = 4 * 1024 * 1024;
}
