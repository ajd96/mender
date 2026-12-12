namespace Mender.Hl7.V2.Anonymisation;

/// <summary>The result of <see cref="Anonymiser.Anonymise"/>. Holds counts, paths and categories, never values.</summary>
public sealed class AnonymisationResult
{
    internal AnonymisationResult(
        string profile,
        bool succeeded,
        IReadOnlyList<AnonymisationRuleCount> ruleCounts,
        int segmentsRemoved,
        IReadOnlyList<AnonymisationLeak> leaks,
        IReadOnlyList<Hl7Diagnostic> diagnostics)
    {
        Profile = profile;
        Succeeded = succeeded;
        RuleCounts = ruleCounts;
        SegmentsRemoved = segmentsRemoved;
        Leaks = leaks;
        Diagnostics = diagnostics;
    }

    /// <summary>The profile's name.</summary>
    public string Profile { get; }

    /// <summary>
    /// True when every rule ran and the leak check passed. When false the message is as it was before the run,
    /// and must not be released.
    /// </summary>
    public bool Succeeded { get; }

    /// <summary>How many values each rule changed, in rule order. Rules that changed nothing are left out.</summary>
    public IReadOnlyList<AnonymisationRuleCount> RuleCounts { get; }

    /// <summary>Segments removed by segment rules and the Z-segment policy.</summary>
    public int SegmentsRemoved { get; }

    /// <summary>Where the leak check found original values: field and category only.</summary>
    public IReadOnlyList<AnonymisationLeak> Leaks { get; }

    /// <summary>Errors and warnings. Fixed text; never values.</summary>
    public IReadOnlyList<Hl7Diagnostic> Diagnostics { get; }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() =>
        $"{Profile}: {(Succeeded ? "anonymised" : "failed")} ({RuleCounts.Sum(c => c.Count)} values, {SegmentsRemoved} segments removed, {Leaks.Count} leaks)";
}

/// <summary>How many values one rule changed.</summary>
/// <param name="Rule">The rule's label, e.g. <c>pseudonymise PID-3.1</c>.</param>
/// <param name="Count">Values changed, or segments removed for a segment rule.</param>
public sealed record AnonymisationRuleCount(string Rule, int Count);

/// <summary>An original value found in the output by the leak check.</summary>
/// <param name="Location">The field, e.g. <c>PV1[1]-7</c>.</param>
/// <param name="Category">What kind of original value was found.</param>
public sealed record AnonymisationLeak(string Location, LeakCategory Category);
