using System.Diagnostics;

namespace Mender.Hl7.V2.Transform.Internal;

/// <summary>A transform compiled into a tree of steps. Immutable; one instance serves every message.</summary>
internal sealed class CompiledTransform(
    string name,
    IReadOnlyList<string> versions,
    IReadOnlyList<string> messageTypes,
    bool strict,
    TransformBudget budget,
    TimeProvider timeProvider,
    StepNode[] steps) : ITransform
{
    public string Name { get; } = name;

    internal int StepCount => steps.Length;

    public bool AppliesTo(IReadOnlyHl7Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (versions.Count > 0 && !Contains(versions, message.Version.Value))
        {
            return false;
        }

        if (messageTypes.Count == 0)
        {
            return true;
        }

        var type = message.MessageType;
        foreach (var candidate in messageTypes)
        {
            if (type.Length == candidate.Length
                ? string.Equals(type, candidate, StringComparison.Ordinal)
                : type.Length > candidate.Length && type[candidate.Length] == message.Delimiters.Component &&
                  type.StartsWith(candidate, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public TransformResult Apply(Hl7Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.IsFrozen)
        {
            throw new InvalidOperationException("A frozen message cannot be transformed. Call Clone() first, or use DryRun.");
        }

        if (!AppliesTo(message))
        {
            return new TransformResult(
                Name,
                TransformOutcome.NotApplicable,
                [],
                [Hl7Diagnostic.Info(TransformDiagnosticCodes.NotApplicable, "The message's version or type is not in the transform's appliesTo.")],
                0,
                isDryRun: false);
        }

        using var activity = Hl7Telemetry.ActivitySource.StartActivity("hl7.transform");
        activity?.SetTag("hl7.transform.name", Name);

        var checkpoint = message.CreateCheckpoint();
        var changesBefore = message.Changes.Count;
        var savedPolicy = message.EditPolicy;
        if (strict)
        {
            message.EditPolicy = new EditPolicy { AutoExpand = false, TreatLiteralNullAsSetNull = savedPolicy.TreatLiteralNullAsSetNull };
        }

        var context = new ExecutionContext(message, budget, timeProvider, strict, cancellationToken);
        var outcome = TransformOutcome.Rejected;
        try
        {
            var ok = true;
            foreach (var step in steps)
            {
                if (!step.Run(context, null))
                {
                    ok = false;
                    break;
                }
            }

            if (!ok)
            {
                message.RestoreCheckpoint(checkpoint);
                return new TransformResult(Name, TransformOutcome.Rejected, [], [.. context.Diagnostics], context.Operations, isDryRun: false);
            }

            outcome = TransformOutcome.Applied;
            var all = message.Changes;
            var changes = new Hl7Change[all.Count - changesBefore];
            for (var i = 0; i < changes.Length; i++)
            {
                changes[i] = all[changesBefore + i];
            }

            return new TransformResult(Name, TransformOutcome.Applied, changes, [.. context.Diagnostics], context.Operations, isDryRun: false);
        }
        catch
        {
            // Cancellation or a bug in a custom step: the run is still atomic.
            message.RestoreCheckpoint(checkpoint);
            throw;
        }
        finally
        {
            context.RestoreLog();
            message.EditPolicy = savedPolicy;
            var outcomeTag = new KeyValuePair<string, object?>("hl7.transform.outcome", outcome == TransformOutcome.Applied ? "applied" : "rejected");
            Hl7Telemetry.TransformDuration.Record(
                context.Elapsed.TotalMilliseconds,
                new KeyValuePair<string, object?>("hl7.transform.name", Name),
                outcomeTag);
            if (activity is not null)
            {
                activity.SetTag(outcomeTag.Key, outcomeTag.Value);
                if (outcome != TransformOutcome.Applied)
                {
                    activity.SetStatus(ActivityStatusCode.Error);
                }
            }
        }
    }

    public TransformResult DryRun(IReadOnlyHl7Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var copy = message.Clone();
        var result = Apply(copy, cancellationToken);
        var changes = new Hl7Change[result.Changes.Count];
        for (var i = 0; i < changes.Length; i++)
        {
            var c = result.Changes[i];
            changes[i] = new Hl7Change(c.Kind, c.Path, c.Step);
        }

        return new TransformResult(Name, result.Outcome, changes, result.Diagnostics, result.Operations, isDryRun: true);
    }

    public override string ToString() => $"Transform {Name} [{steps.Length} steps]";

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (var item in list)
        {
            if (string.Equals(item, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
