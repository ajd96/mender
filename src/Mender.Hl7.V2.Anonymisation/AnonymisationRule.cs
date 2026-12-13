namespace Mender.Hl7.V2.Anonymisation;

/// <summary>What a rule does to the values it selects.</summary>
public enum AnonymisationAction
{
    /// <summary>Keyed HMAC-SHA256, formatted to keep the value's shape: digits stay digits, letters keep their case, other characters are kept.</summary>
    Pseudonymise = 0,

    /// <summary>Moves dates by the patient's offset, keeping precision and the time part.</summary>
    ShiftDate = 1,

    /// <summary>Reduces detail; see <see cref="GeneraliseMode"/>.</summary>
    Generalise = 2,

    /// <summary>Replaces each non-empty value with fixed text.</summary>
    Redact = 3,

    /// <summary>Clears the values, or removes the segment when the rule has no field.</summary>
    Drop = 4,
}

/// <summary>How a <see cref="AnonymisationAction.Generalise"/> rule reduces detail.</summary>
public enum GeneraliseMode
{
    /// <summary>A date or timestamp becomes its year, e.g. <c>19800101</c> becomes <c>1980</c>.</summary>
    DateToYear = 0,

    /// <summary>A UK postcode becomes its outward code, e.g. <c>TE1 1ST</c> becomes <c>TE1</c>.</summary>
    PostcodeToOutwardCode = 1,
}

/// <summary>
/// The kind of original value a rule removes. The leak check fails a message whose output still holds an
/// original value of a checked kind. Values of other kinds are changed but not checked, because short or
/// common words (street names, towns) would match unrelated text.
/// </summary>
public enum LeakCategory
{
    /// <summary>Not checked.</summary>
    None = 0,

    /// <summary>An identifier, such as a hospital or NHS number. Checked word by word.</summary>
    Identifier = 1,

    /// <summary>A person's name. Checked word by word.</summary>
    Name = 2,

    /// <summary>A postcode. Checked with spaces removed.</summary>
    Postcode = 3,

    /// <summary>A birth date. Checked as the start of any date in the output.</summary>
    BirthDate = 4,
}

/// <summary>
/// One anonymisation rule: an action applied to a path in every matching segment. Paths are segment
/// paths such as <c>PID-3.1</c> or <c>NK1-2</c>. A path without a segment index applies to every
/// occurrence of the segment, and a path without a repetition applies to every repetition.
/// </summary>
public sealed record AnonymisationRule
{
    /// <summary>The text <see cref="Redact"/> writes when no text is given.</summary>
    public const string DefaultRedaction = "REDACTED";

    private AnonymisationRule(Hl7Path? path, string segmentId, AnonymisationAction action, LeakCategory category)
    {
        Path = path;
        SegmentId = segmentId;
        Action = action;
        LeakCategory = category;
    }

    /// <summary>The path the rule changes, or null for a rule that removes whole segments.</summary>
    public Hl7Path? Path { get; }

    /// <summary>The segment the rule applies to.</summary>
    public string SegmentId { get; }

    /// <summary>What the rule does.</summary>
    public AnonymisationAction Action { get; }

    /// <summary>How a <see cref="AnonymisationAction.Generalise"/> rule reduces detail.</summary>
    public GeneraliseMode GeneraliseMode { get; private init; }

    /// <summary>The text a <see cref="AnonymisationAction.Redact"/> rule writes.</summary>
    public string RedactionText { get; private init; } = DefaultRedaction;

    /// <summary>The kind of original value the leak check looks for after this rule has run.</summary>
    public LeakCategory LeakCategory { get; private init; }

    /// <summary>A field of the same segment, relative like <c>2</c>, that must hold one of <see cref="ConditionValues"/>; null when the rule always applies.</summary>
    public string? ConditionPath { get; private init; }

    /// <summary>The values that satisfy <see cref="ConditionPath"/>, compared without case.</summary>
    public IReadOnlyList<string> ConditionValues { get; private init; } = [];

    /// <summary>A label for reports: action and path, e.g. <c>pseudonymise PID-3.1</c>. Never a value.</summary>
    public string Label => Action switch
    {
        AnonymisationAction.Drop when Path is null => "drop " + SegmentId,
        AnonymisationAction.Generalise => (GeneraliseMode == GeneraliseMode.DateToYear ? "generalise-year " : "generalise-postcode ") + Path,
        AnonymisationAction.ShiftDate => "shiftDate " + Path,
        _ => Action.ToString().ToLowerInvariant() + " " + Path,
    };

    /// <summary>Pseudonymises the values at a path. The leak check treats the originals as identifiers.</summary>
    public static AnonymisationRule Pseudonymise(string path) => Create(path, AnonymisationAction.Pseudonymise, LeakCategory.Identifier);

    /// <summary>Shifts the dates at a path by the patient's offset. The originals are not leak-checked; use <see cref="WithLeakCategory"/> for a birth date.</summary>
    public static AnonymisationRule ShiftDate(string path) => Create(path, AnonymisationAction.ShiftDate, LeakCategory.None);

    /// <summary>Reduces the detail of the values at a path.</summary>
    public static AnonymisationRule Generalise(string path, GeneraliseMode mode) =>
        Create(path, AnonymisationAction.Generalise, mode == GeneraliseMode.PostcodeToOutwardCode ? LeakCategory.Postcode : LeakCategory.None) with { GeneraliseMode = mode };

    /// <summary>Replaces each non-empty value at a path with <paramref name="text"/>. The originals are not leak-checked; use <see cref="WithLeakCategory"/> for names.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty or holds a control character.</exception>
    public static AnonymisationRule Redact(string path, string text = DefaultRedaction)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        if (text.Any(char.IsControl))
        {
            throw new ArgumentException("Redaction text cannot contain control characters.", nameof(text));
        }

        return Create(path, AnonymisationAction.Redact, LeakCategory.None) with { RedactionText = text };
    }

    /// <summary>Clears the values at a path: every repetition when the path names a field.</summary>
    public static AnonymisationRule Drop(string path) => Create(path, AnonymisationAction.Drop, LeakCategory.None);

    /// <summary>Removes every segment with this id.</summary>
    /// <exception cref="ArgumentException">The id is not a segment id, or is <c>MSH</c>.</exception>
    public static AnonymisationRule DropSegment(string segmentId)
    {
        ArgumentNullException.ThrowIfNull(segmentId);
        if (!Hl7Path.IsSegmentId(segmentId) || segmentId == "MSH")
        {
            throw new ArgumentException("Expected a segment id other than MSH.", nameof(segmentId));
        }

        return new AnonymisationRule(null, segmentId, AnonymisationAction.Drop, LeakCategory.None);
    }

    /// <summary>A copy of this rule whose originals the leak check looks for as <paramref name="category"/>.</summary>
    public AnonymisationRule WithLeakCategory(LeakCategory category) => this with { LeakCategory = category };

    /// <summary>
    /// A copy of this rule that applies only to segments whose field <paramref name="relativePath"/>
    /// (e.g. <c>2</c> for OBX-2) holds one of <paramref name="values"/>, compared without case.
    /// </summary>
    /// <exception cref="ArgumentException">The path does not parse, or no values are given.</exception>
    public AnonymisationRule When(string relativePath, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0)
        {
            throw new ArgumentException("Give at least one value.", nameof(values));
        }

        if (!Hl7Path.TryParse(SegmentId + "-" + relativePath, out var parsed, out _) || parsed.HasWildcard || parsed.SegmentOccurrence != Hl7Path.Unspecified)
        {
            throw new ArgumentException("Expected a path relative to the segment, such as '2'.", nameof(relativePath));
        }

        return this with { ConditionPath = relativePath, ConditionValues = [.. values] };
    }

    /// <summary>The rule's label.</summary>
    public override string ToString() => Label;

    private static AnonymisationRule Create(string path, AnonymisationAction action, LeakCategory category)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Hl7Path.TryParse(path, out var parsed, out _) || parsed.Groups.Count > 0 || parsed.Repetition == Hl7Path.Append || parsed.Field < 1)
        {
            throw new ArgumentException("Expected a segment path with a field, such as 'PID-3.1'.", nameof(path));
        }

        if (parsed.SegmentId == "MSH" && parsed.Field <= 2)
        {
            throw new ArgumentException("MSH-1 and MSH-2 hold the delimiters and cannot be anonymised.", nameof(path));
        }

        return new AnonymisationRule(parsed, parsed.SegmentId, action, category);
    }
}
