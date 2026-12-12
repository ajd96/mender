using System.Globalization;
using Mender.Hl7.V2.Anonymisation.Internal;

namespace Mender.Hl7.V2.Anonymisation;

/// <summary>
/// Applies an <see cref="AnonymisationProfile"/> to messages. Thread-safe once created; create one per
/// profile and key and reuse it.
/// </summary>
/// <remarks>
/// Edits never modify the message's original buffer (ADR-014), so an anonymised <see cref="Hl7Message"/>
/// still holds the originals in memory (for example through <see cref="Hl7Message.RevertAll"/>). Serialise the
/// result with <see cref="Hl7Message.ToEr7String"/> and release the message; never pass the message object on.
/// The change log records paths only, whatever the message's <see cref="Hl7Message.ChangeLogOptions"/> say.
/// Anonymisation reduces risk but does not guarantee anonymity: output needs information governance sign-off
/// before it leaves a controlled environment.
/// </remarks>
public sealed class Anonymiser
{
    private const int MaxProbe = 1000;

    private readonly AnonymiserOptions _options;
    private readonly Pseudonyms _pseudonyms;
    private readonly Hl7Path _patientIdPath;

    /// <summary>Creates an anonymiser.</summary>
    /// <exception cref="ArgumentException"><see cref="AnonymiserOptions.PatientIdentifierPath"/> is not a segment path with a field.</exception>
    public Anonymiser(AnonymisationProfile profile, AnonymiserOptions options)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(options);
        if (!Hl7Path.TryParse(options.PatientIdentifierPath, out var path, out _) || path.Groups.Count > 0 || path.Field < 1 || path.Repetition == Hl7Path.Append)
        {
            throw new ArgumentException("PatientIdentifierPath must be a segment path with a field, such as 'PID-3.1'.", nameof(options));
        }

        Profile = profile;
        _options = options;
        _patientIdPath = path;
        _pseudonyms = new Pseudonyms(options.Key, options.NhsNumberRange);
    }

    /// <summary>The profile this anonymiser applies.</summary>
    public AnonymisationProfile Profile { get; }

    /// <summary>
    /// Anonymises a message in place. When the result fails (a leak or a failed edit) the message is returned
    /// to its state before the call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The message is frozen.</exception>
    public AnonymisationResult Anonymise(Hl7Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.IsFrozen)
        {
            throw new InvalidOperationException("A frozen message cannot be anonymised.");
        }

        var checkpoint = message.CreateCheckpoint();
        var changeLog = message.ChangeLogOptions;
        message.ChangeLogOptions = new ChangeLogOptions { CaptureValues = false, Step = "anonymise:" + Profile.Name };
        try
        {
            var run = new Run(this, message);
            var ok = run.Execute();
            if (ok && _options.LeakCheck)
            {
                ok = run.CheckLeaks();
            }

            if (!ok)
            {
                message.RestoreCheckpoint(checkpoint);
                return new AnonymisationResult(Profile.Name, false, [], 0, run.Leaks, run.Diagnostics);
            }

            return new AnonymisationResult(Profile.Name, true, run.Counts(), run.SegmentsRemoved, [], run.Diagnostics);
        }
        catch
        {
            message.RestoreCheckpoint(checkpoint);
            throw;
        }
        finally
        {
            message.ChangeLogOptions = changeLog;
        }
    }

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>How many positions exist, probing 1, 2, 3 and so on.</summary>
    private static int Count(Func<int, bool> exists)
    {
        var count = 0;
        while (count < MaxProbe && exists(count + 1))
        {
            count++;
        }

        return count;
    }

    /// <summary>The state of one call.</summary>
    private sealed class Run(Anonymiser owner, Hl7Message message)
    {
        private readonly int[] _counts = new int[owner.Profile.Rules.Count];
        private readonly Dictionary<string, LeakCategory> _words = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _postcodes = new(StringComparer.Ordinal);
        private readonly HashSet<string> _birthDates = new(StringComparer.Ordinal);
        private int? _dateOffset;

        public List<Hl7Diagnostic> Diagnostics { get; } = [];

        public List<AnonymisationLeak> Leaks { get; } = [];

        public int SegmentsRemoved { get; private set; }

        public List<AnonymisationRuleCount> Counts()
        {
            var result = new List<AnonymisationRuleCount>();
            for (var i = 0; i < _counts.Length; i++)
            {
                if (_counts[i] > 0)
                {
                    result.Add(new AnonymisationRuleCount(owner.Profile.Rules[i].Label, _counts[i]));
                }
            }

            return result;
        }

        public bool Execute()
        {
            // The patient identifier is read before any rule runs, so it is the original value.
            var patientId = FirstValue(owner._patientIdPath);
            var rules = owner.Profile.Rules;
            for (var i = 0; i < rules.Count; i++)
            {
                if (!Apply(i, rules[i], patientId))
                {
                    return false;
                }
            }

            if (owner.Profile.RemoveZSegments)
            {
                foreach (var segment in message.Segments.ToList())
                {
                    if (segment.SegmentId[0] == 'Z' && !owner.Profile.AllowedZSegments.Contains(segment.SegmentId))
                    {
                        if (!Check(message.RemoveSegment(segment), "remove Z-segments"))
                        {
                            return false;
                        }

                        SegmentsRemoved++;
                    }
                }
            }

            return true;
        }

        public bool CheckLeaks()
        {
            if (_words.Count == 0 && _postcodes.Count == 0 && _birthDates.Count == 0)
            {
                return true;
            }

            var separator = message.Delimiters.Field;
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var segment in message.Segments)
            {
                var occurrence = occurrences[segment.SegmentId] = occurrences.GetValueOrDefault(segment.SegmentId) + 1;
                var fields = message.GetSegmentText(segment).Split(separator);
                var isMsh = segment.SegmentId == "MSH";
                for (var f = 1; f < fields.Length; f++)
                {
                    // MSH-2 (the encoding characters) cannot hold a value.
                    if (isMsh && f == 1)
                    {
                        continue;
                    }

                    var category = FindLeak(fields[f]);
                    if (category != LeakCategory.None)
                    {
                        var location = segment.SegmentId + "[" + Num(occurrence) + "]-" + Num(isMsh ? f + 1 : f);
                        Leaks.Add(new AnonymisationLeak(location, category));
                        Diagnostics.Add(new Hl7Diagnostic(
                            AnonymisationDiagnosticCodes.LeakDetected,
                            Hl7DiagnosticSeverity.Error,
                            "An original value was found in the anonymised output.",
                            location)
                        {
                            SensitiveArguments = new Dictionary<string, string?> { ["category"] = category.ToString() },
                        });
                    }
                }
            }

            return Leaks.Count == 0;
        }

        private LeakCategory FindLeak(string field)
        {
            foreach (var word in Words(field))
            {
                if (_words.TryGetValue(word, out var category))
                {
                    return category;
                }

                if (_birthDates.Count > 0 && word.Length >= 8 && _birthDates.Contains(word[..8]))
                {
                    return LeakCategory.BirthDate;
                }
            }

            if (_postcodes.Count > 0)
            {
                var compact = string.Concat(field.Where(char.IsLetterOrDigit)).ToUpperInvariant();
                foreach (var postcode in _postcodes)
                {
                    if (compact.Contains(postcode, StringComparison.Ordinal))
                    {
                        return LeakCategory.Postcode;
                    }
                }
            }

            return LeakCategory.None;
        }

        private static IEnumerable<string> Words(string text)
        {
            var start = -1;
            for (var i = 0; i <= text.Length; i++)
            {
                var letter = i < text.Length && char.IsLetterOrDigit(text[i]);
                if (letter && start < 0)
                {
                    start = i;
                }
                else if (!letter && start >= 0)
                {
                    yield return text[start..i];
                    start = -1;
                }
            }
        }

        private bool Apply(int index, AnonymisationRule rule, string? patientId)
        {
            var segments = Segments(rule.SegmentId, rule.Path?.SegmentOccurrence ?? Hl7Path.Unspecified);
            foreach (var (segment, occurrence) in segments)
            {
                if (rule.ConditionPath is { } condition)
                {
                    var actual = message.Get(segment, condition).Text;
                    if (!rule.ConditionValues.Any(v => string.Equals(v, actual, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                }

                if (rule.Path is null)
                {
                    if (!Check(message.RemoveSegment(segment), rule.Label))
                    {
                        return false;
                    }

                    _counts[index]++;
                    SegmentsRemoved++;
                    continue;
                }

                if (rule.Action == AnonymisationAction.Drop)
                {
                    if (!Drop(index, rule, segment, occurrence))
                    {
                        return false;
                    }

                    continue;
                }

                foreach (var leaf in Leaves(rule, segment))
                {
                    var value = message.Get(segment, leaf);
                    if (value.State != Hl7ValueState.Present || value.Text.Length == 0)
                    {
                        continue;
                    }

                    if (!Rewrite(index, rule, segment, leaf, value.Text, patientId))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private bool Rewrite(int index, AnonymisationRule rule, Hl7SegmentHandle segment, string leaf, string original, string? patientId)
        {
            Register(rule.LeakCategory, original);
            string? replacement;
            switch (rule.Action)
            {
                case AnonymisationAction.Pseudonymise:
                    replacement = owner._pseudonyms.Pseudonymise(original);
                    break;
                case AnonymisationAction.Redact:
                    replacement = rule.RedactionText;
                    break;
                case AnonymisationAction.ShiftDate:
                    replacement = Values.TryShiftDate(original, DateOffset(patientId), out var shifted) ? shifted : null;
                    break;
                case AnonymisationAction.Generalise when rule.GeneraliseMode == GeneraliseMode.DateToYear:
                    replacement = Values.TryYear(original, out var year) ? year : null;
                    break;
                default:
                    replacement = Values.TryOutwardCode(original, out var outward) ? outward : null;
                    break;
            }

            if (replacement is null)
            {
                // Not a date or postcode: clear it rather than leave a value that may identify someone.
                var code = rule.Action == AnonymisationAction.Generalise && rule.GeneraliseMode == GeneraliseMode.PostcodeToOutwardCode
                    ? AnonymisationDiagnosticCodes.InvalidPostcode
                    : AnonymisationDiagnosticCodes.InvalidDate;
                var text = code == AnonymisationDiagnosticCodes.InvalidPostcode
                    ? "The value is not a UK postcode, so it was cleared."
                    : "The value is not an HL7 date, so it was cleared.";
                Diagnostics.Add(new Hl7Diagnostic(code, Hl7DiagnosticSeverity.Warning, text, segment.SegmentId + "-" + leaf));
                if (!Check(message.Clear(segment, leaf), rule.Label))
                {
                    return false;
                }

                _counts[index]++;
                return true;
            }

            if (string.Equals(replacement, original, StringComparison.Ordinal))
            {
                return true;
            }

            if (!Check(message.Set(segment, leaf, replacement), rule.Label))
            {
                return false;
            }

            _counts[index]++;
            return true;
        }

        private bool Drop(int index, AnonymisationRule rule, Hl7SegmentHandle segment, int occurrence)
        {
            var path = rule.Path!;
            if (path.Component == Hl7Path.Unspecified && path.Repetition == Hl7Path.Unspecified)
            {
                // A whole field: remove every repetition, last first. Removing the only one empties the field.
                var repetitions = Count(r => message.Get(segment, Num(path.Field) + "[" + Num(r) + "]").Exists);
                var field = Hl7Path.Create(path.SegmentId, path.Field, segmentOccurrence: occurrence);
                var any = false;
                for (var r = 1; r <= repetitions && !any; r++)
                {
                    any = message.Get(segment, Num(path.Field) + "[" + Num(r) + "]").State != Hl7ValueState.Empty;
                }

                if (!any)
                {
                    return true;
                }

                for (var r = repetitions; r >= 1; r--)
                {
                    if (!Check(message.RemoveRepetition(field, r), rule.Label))
                    {
                        return false;
                    }
                }

                _counts[index]++;
                return true;
            }

            foreach (var target in Repetitions(path, segment))
            {
                var relative = target;
                if (path.Component > 0)
                {
                    relative += "." + Num(path.Component);
                    if (path.SubComponent > 0)
                    {
                        relative += "." + Num(path.SubComponent);
                    }
                }

                if (message.Get(segment, relative).State == Hl7ValueState.Empty)
                {
                    continue;
                }

                if (!Check(message.Clear(segment, relative), rule.Label))
                {
                    return false;
                }

                _counts[index]++;
            }

            return true;
        }

        /// <summary>Relative paths of every repetition a rule's path selects, e.g. <c>3[1]</c>, <c>3[2]</c>.</summary>
        private List<string> Repetitions(Hl7Path path, Hl7SegmentHandle segment)
        {
            var field = Num(path.Field);
            if (path.Repetition > 0)
            {
                return [field + "[" + Num(path.Repetition) + "]"];
            }

            var count = Count(r => message.Get(segment, field + "[" + Num(r) + "]").Exists);
            var result = new List<string>(count);
            for (var r = 1; r <= count; r++)
            {
                result.Add(field + "[" + Num(r) + "]");
            }

            return result;
        }

        /// <summary>
        /// Relative paths of every leaf a rule changes. Date rules without a component take component 1 only,
        /// so a TS field's degree-of-precision component is left alone.
        /// </summary>
        private IEnumerable<string> Leaves(AnonymisationRule rule, Hl7SegmentHandle segment)
        {
            var path = rule.Path!;
            var datesOnly = rule.Action == AnonymisationAction.ShiftDate ||
                            (rule.Action == AnonymisationAction.Generalise && rule.GeneraliseMode == GeneraliseMode.DateToYear);
            foreach (var repetition in Repetitions(path, segment))
            {
                var component = path.Component > 0 ? path.Component : datesOnly ? 1 : Hl7Path.Unspecified;
                var components = component > 0 ? [component] : Enumerable.Range(1, Math.Max(1, Count(c => message.Get(segment, repetition + "." + Num(c)).Exists))).ToArray();
                foreach (var c in components)
                {
                    var prefix = repetition + "." + Num(c);
                    var sub = path.SubComponent > 0 ? path.SubComponent : datesOnly ? 1 : Hl7Path.Unspecified;
                    if (sub > 0)
                    {
                        yield return prefix + "." + Num(sub);
                        continue;
                    }

                    var subs = Math.Max(1, Count(s => message.Get(segment, prefix + "." + Num(s)).Exists));
                    for (var s = 1; s <= subs; s++)
                    {
                        yield return prefix + "." + Num(s);
                    }
                }
            }
        }

        private List<(Hl7SegmentHandle Segment, int Occurrence)> Segments(string segmentId, int occurrence)
        {
            var all = message.FindSegments(segmentId);
            var result = new List<(Hl7SegmentHandle, int)>();
            for (var i = 0; i < all.Count; i++)
            {
                if (occurrence <= 0 || occurrence == i + 1)
                {
                    result.Add((all[i], i + 1));
                }
            }

            return result;
        }

        private string? FirstValue(Hl7Path path)
        {
            var probe = AnonymisationRule.Pseudonymise(path.ToString());
            foreach (var (segment, _) in Segments(path.SegmentId, path.SegmentOccurrence))
            {
                foreach (var leaf in Leaves(probe, segment))
                {
                    var value = message.Get(segment, leaf);
                    if (value.State == Hl7ValueState.Present && value.Text.Length > 0)
                    {
                        return value.Text;
                    }
                }
            }

            return null;
        }

        private int DateOffset(string? patientId)
        {
            if (_dateOffset is { } offset)
            {
                return offset;
            }

            if (patientId is null)
            {
                Diagnostics.Add(new Hl7Diagnostic(
                    AnonymisationDiagnosticCodes.NoPatientIdentifier,
                    Hl7DiagnosticSeverity.Warning,
                    "The message has no patient identifier, so dates were shifted by the key's fallback offset.",
                    owner._patientIdPath.ToString()));
            }

            _dateOffset = owner._pseudonyms.DateOffset(patientId ?? string.Empty, owner._options.MaxDateShiftDays);
            return _dateOffset.Value;
        }

        private void Register(LeakCategory category, string original)
        {
            switch (category)
            {
                case LeakCategory.Identifier or LeakCategory.Name:
                    foreach (var word in Words(original))
                    {
                        if (word.Length >= owner._options.MinimumLeakWordLength)
                        {
                            _words.TryAdd(word, category);
                        }
                    }

                    break;
                case LeakCategory.Postcode:
                    var postcode = string.Concat(original.Where(char.IsLetterOrDigit)).ToUpperInvariant();
                    if (postcode.Length >= Math.Max(4, owner._options.MinimumLeakWordLength))
                    {
                        _postcodes.Add(postcode);
                    }

                    break;
                case LeakCategory.BirthDate when Values.DatePart(original) is { } date:
                    _birthDates.Add(date);
                    break;
            }
        }

        private bool Check(EditResult result, string rule)
        {
            if (result.Succeeded)
            {
                return true;
            }

            Diagnostics.Add(new Hl7Diagnostic(
                AnonymisationDiagnosticCodes.EditFailed,
                Hl7DiagnosticSeverity.Error,
                "An anonymisation edit failed; the message was not changed.",
                rule)
            {
                SensitiveArguments = new Dictionary<string, string?> { ["editCode"] = result.Diagnostic?.Code },
            });
            return false;
        }
    }
}
