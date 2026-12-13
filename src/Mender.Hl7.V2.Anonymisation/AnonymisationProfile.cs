namespace Mender.Hl7.V2.Anonymisation;

/// <summary>A named, ordered set of rules plus the Z-segment policy. Immutable.</summary>
public sealed class AnonymisationProfile
{
    /// <summary>Creates a profile.</summary>
    /// <param name="name">A name for reports and the change log.</param>
    /// <param name="rules">The rules, run in order.</param>
    /// <param name="removeZSegments">True to remove every Z-segment not in <paramref name="allowedZSegments"/>.</param>
    /// <param name="allowedZSegments">Z-segments kept when <paramref name="removeZSegments"/> is true. Allow only segments known to hold no personal data.</param>
    public AnonymisationProfile(string name, IEnumerable<AnonymisationRule> rules, bool removeZSegments = true, IEnumerable<string>? allowedZSegments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(rules);
        Name = name;
        Rules = [.. rules];
        if (Rules.Any(r => r is null))
        {
            throw new ArgumentException("Rules cannot be null.", nameof(rules));
        }

        RemoveZSegments = removeZSegments;
        AllowedZSegments = new HashSet<string>(allowedZSegments ?? [], StringComparer.Ordinal);
    }

    /// <summary>The profile's name.</summary>
    public string Name { get; }

    /// <summary>The rules, in the order they run.</summary>
    public IReadOnlyList<AnonymisationRule> Rules { get; }

    /// <summary>True to remove Z-segments that are not allow-listed.</summary>
    public bool RemoveZSegments { get; }

    /// <summary>Z-segments kept when <see cref="RemoveZSegments"/> is true.</summary>
    public IReadOnlySet<string> AllowedZSegments { get; }

    /// <summary>
    /// The built-in <c>uk-test-data</c> profile: pseudonymised PID, MRG, NK1, GT1, IN1 and IN2 identifiers;
    /// redacted names and addresses; shifted dates of birth, death, admission and discharge; the PID-11 postcode generalised to its
    /// outward code; phone numbers, NTE-3 and free-text OBX-5 (TX, FT) dropped; Z-segments removed unless
    /// allow-listed. The leak check looks for the original identifiers, patient and next-of-kin names,
    /// postcode and date of birth.
    /// </summary>
    public static AnonymisationProfile UkTestData(UkTestDataOptions? options = null)
    {
        options ??= new UkTestDataOptions();
        var rules = new List<AnonymisationRule>();

        // Patient identification.
        foreach (var field in new[] { "PID-2.1", "PID-3.1", "PID-4.1", "PID-18.1", "PID-19", "PID-20.1", "PID-21.1" })
        {
            rules.Add(AnonymisationRule.Pseudonymise(field));
        }

        foreach (var field in new[] { "PID-5", "PID-6", "PID-9" })
        {
            rules.Add(AnonymisationRule.Redact(field).WithLeakCategory(LeakCategory.Name));
        }

        rules.Add(AnonymisationRule.ShiftDate("PID-7").WithLeakCategory(LeakCategory.BirthDate));
        rules.Add(AnonymisationRule.ShiftDate("PID-29"));
        rules.Add(AnonymisationRule.Generalise("PID-11.5", GeneraliseMode.PostcodeToOutwardCode));
        foreach (var component in new[] { 1, 2, 3, 4, 8, 9, 10 })
        {
            rules.Add(AnonymisationRule.Redact("PID-11." + component.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        rules.Add(AnonymisationRule.Redact("PID-23"));
        foreach (var field in new[] { "PID-13", "PID-14", "PID-40" })
        {
            rules.Add(AnonymisationRule.Drop(field));
        }

        // Merges link to the prior identifiers, so they get the same pseudonyms.
        foreach (var field in new[] { "MRG-1.1", "MRG-2.1", "MRG-3.1", "MRG-4.1" })
        {
            rules.Add(AnonymisationRule.Pseudonymise(field));
        }
        rules.Add(AnonymisationRule.Redact("MRG-7").WithLeakCategory(LeakCategory.Name));

        // Next of kin.
        rules.Add(AnonymisationRule.Redact("NK1-2").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.Redact("NK1-4"));
        rules.Add(AnonymisationRule.Drop("NK1-5"));
        rules.Add(AnonymisationRule.Drop("NK1-6"));
        rules.Add(AnonymisationRule.ShiftDate("NK1-16"));
        rules.Add(AnonymisationRule.Redact("NK1-30").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.Drop("NK1-31"));
        rules.Add(AnonymisationRule.Redact("NK1-32"));
        rules.Add(AnonymisationRule.Pseudonymise("NK1-33.1"));
        rules.Add(AnonymisationRule.Pseudonymise("NK1-37"));

        // Guarantor.
        rules.Add(AnonymisationRule.Pseudonymise("GT1-2.1"));
        rules.Add(AnonymisationRule.Redact("GT1-3").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.Redact("GT1-4").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.Redact("GT1-5"));
        rules.Add(AnonymisationRule.Drop("GT1-6"));
        rules.Add(AnonymisationRule.Drop("GT1-7"));
        rules.Add(AnonymisationRule.ShiftDate("GT1-8"));
        rules.Add(AnonymisationRule.Pseudonymise("GT1-12"));
        rules.Add(AnonymisationRule.Redact("GT1-16"));
        rules.Add(AnonymisationRule.Redact("GT1-17"));
        rules.Add(AnonymisationRule.Drop("GT1-18"));

        // Insurance.
        rules.Add(AnonymisationRule.Redact("IN1-16").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.ShiftDate("IN1-18"));
        rules.Add(AnonymisationRule.Redact("IN1-19"));
        rules.Add(AnonymisationRule.Pseudonymise("IN1-36"));
        rules.Add(AnonymisationRule.Pseudonymise("IN1-49.1"));
        foreach (var field in new[] { "IN2-1.1", "IN2-2", "IN2-6", "IN2-8", "IN2-61.1" })
        {
            rules.Add(AnonymisationRule.Pseudonymise(field));
        }

        rules.Add(AnonymisationRule.Redact("IN2-7").WithLeakCategory(LeakCategory.Name));
        rules.Add(AnonymisationRule.Drop("IN2-63"));

        // Episode dates move with the patient's other dates, so lengths of stay hold.
        rules.Add(AnonymisationRule.ShiftDate("PV1-44"));
        rules.Add(AnonymisationRule.ShiftDate("PV1-45"));

        // Free text.
        rules.Add(AnonymisationRule.Drop("NTE-3"));
        rules.Add(AnonymisationRule.Drop("OBX-5").When("2", "TX", "FT"));

        if (options.PseudonymiseStaff)
        {
            foreach (var field in new[] { "PV1-7", "PV1-8", "PV1-9", "PV1-17" })
            {
                rules.Add(AnonymisationRule.Pseudonymise(field + ".1"));
                for (var component = 2; component <= 6; component++)
                {
                    rules.Add(AnonymisationRule.Redact(field + "." + component.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
        }

        rules.AddRange(options.AdditionalRules);
        return new AnonymisationProfile("uk-test-data", rules, removeZSegments: true, options.AllowedZSegments);
    }
}

/// <summary>Options for <see cref="AnonymisationProfile.UkTestData"/>.</summary>
public sealed class UkTestDataOptions
{
    /// <summary>True to pseudonymise staff ids and redact staff names in PV1-7, 8, 9 and 17. Default false.</summary>
    public bool PseudonymiseStaff { get; init; }

    /// <summary>Z-segments to keep. Allow only segments known to hold no personal data. Default none.</summary>
    public IReadOnlyList<string> AllowedZSegments { get; init; } = [];

    /// <summary>Rules run after the built-in ones, e.g. for local fields.</summary>
    public IReadOnlyList<AnonymisationRule> AdditionalRules { get; init; } = [];
}
