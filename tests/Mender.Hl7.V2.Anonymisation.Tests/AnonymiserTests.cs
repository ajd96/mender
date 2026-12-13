using Mender.Hl7.V2.Transform;
using static Mender.Hl7.V2.Anonymisation.Tests.TestSupport;

namespace Mender.Hl7.V2.Anonymisation.Tests;

public sealed class AnonymiserTests
{
    /// <summary>A name copied into a field the profile does not cover.</summary>
    private const string LeakyMessage =
        "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|L1|P|2.5.1\rPID|1||123456^^^H||LEAKYNAME^ALEX||19800101|||1 X ST^^T^^TE9 9XX\rPV1|1|I|||||D1^LEAKYNAME\rOBX|1|ST|||19800101 and TE9 9XX";

    [Fact]
    public void A_leak_fails_the_message_and_restores_it()
    {
        using var message = Parse(LeakyMessage);
        var before = message.ToEr7String();

        var result = UkTestData().Anonymise(message);

        Assert.False(result.Succeeded);
        Assert.Equal(before, message.ToEr7String());
        Assert.False(message.IsModified);
        Assert.Contains(new AnonymisationLeak("PV1[1]-7", LeakCategory.Name), result.Leaks);
        Assert.Contains(new AnonymisationLeak("OBX[1]-5", LeakCategory.BirthDate), result.Leaks);
        Assert.Empty(result.RuleCounts);
        Assert.All(result.Diagnostics, d => Assert.Equal(AnonymisationDiagnosticCodes.LeakDetected, d.Code));
    }

    [Fact]
    public void Leak_diagnostics_hold_paths_and_categories_never_values()
    {
        using var message = Parse(LeakyMessage);
        var result = UkTestData().Anonymise(message);

        foreach (var diagnostic in result.Diagnostics)
        {
            var text = diagnostic.Message + diagnostic.Location + string.Join(",", diagnostic.SensitiveArguments!.Values);
            Assert.DoesNotContain("LEAKYNAME", text, StringComparison.Ordinal);
            Assert.DoesNotContain("19800101", text, StringComparison.Ordinal);
            Assert.Contains(diagnostic.SensitiveArguments!["category"], new[] { "Name", "BirthDate", "Postcode", "Identifier" });
        }

        Assert.DoesNotContain("LEAKYNAME", result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_postcode_and_an_identifier_are_found_in_free_fields()
    {
        var anonymiser = UkTestData();
        using var message = Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|L1|P|2.5.1\rPID|1||987654^^^H||||||||^^^^TE9 9XX\rOBX|1|ST|||ref 987654 at te99xx");

        var result = anonymiser.Anonymise(message);

        Assert.Equal([LeakCategory.Identifier], result.Leaks.Select(l => l.Category).Distinct());
        using var second = Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|L1|P|2.5.1\rPID|1||987654^^^H||||||||^^^^TE9 9XX\rOBX|1|ST|||at te99xx");
        Assert.Equal(LeakCategory.Postcode, Assert.Single(anonymiser.Anonymise(second).Leaks).Category);
    }

    [Fact]
    public void The_leak_check_can_be_turned_off()
    {
        var anonymiser = new Anonymiser(AnonymisationProfile.UkTestData(), new AnonymiserOptions(TestSupport.Key) { LeakCheck = false });
        using var message = Parse(LeakyMessage);

        Assert.True(anonymiser.Anonymise(message).Succeeded);
        Assert.Contains("LEAKYNAME", message.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public void Short_words_are_not_leak_checked()
    {
        using var message = Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|L1|P|2.5.1\rPID|1||X1^^^H||DO^JO\rPV1|1|I|||||D1^JO^DO");
        var strict = new Anonymiser(AnonymisationProfile.UkTestData(), new AnonymiserOptions(TestSupport.Key) { MinimumLeakWordLength = 2 });

        Assert.True(UkTestData().Anonymise(message).Succeeded);
        message.RevertAll();
        Assert.False(strict.Anonymise(message).Succeeded);
    }

    [Fact]
    public void The_change_log_never_captures_values_and_is_restored()
    {
        using var message = Parse(Rich);
        var options = new ChangeLogOptions { CaptureValues = true };
        message.ChangeLogOptions = options;

        Assert.True(UkTestData().Anonymise(message).Succeeded);

        Assert.Same(options, message.ChangeLogOptions);
        Assert.NotEmpty(message.Changes);
        Assert.All(message.Changes, c => Assert.Null(c.RedactedValue));
        Assert.All(message.Changes, c => Assert.Equal("anonymise:uk-test-data", c.Step));
    }

    [Fact]
    public void The_report_counts_values_per_rule()
    {
        var (_, result) = Run(UkTestData(), Rich);

        Assert.Contains(new AnonymisationRuleCount("pseudonymise PID-3.1", 2), result.RuleCounts);
        Assert.Contains(new AnonymisationRuleCount("redact PID-5", 4), result.RuleCounts);
        Assert.Contains(new AnonymisationRuleCount("drop PID-13", 1), result.RuleCounts);
        Assert.Contains(new AnonymisationRuleCount("drop OBX-5", 2), result.RuleCounts);
        Assert.Equal(2, result.SegmentsRemoved);
        Assert.Equal("uk-test-data", result.Profile);
        Assert.StartsWith("uk-test-data: anonymised (", result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_frozen_message_is_refused()
    {
        using var message = Parse(Rich);
        var frozen = Assert.IsType<Hl7Message>(message.Freeze());
        Assert.Throws<InvalidOperationException>(() => UkTestData().Anonymise(frozen));
    }

    [Fact]
    public void A_patient_identifier_path_must_be_valid()
    {
        Assert.Throws<ArgumentException>(() => new Anonymiser(AnonymisationProfile.UkTestData(), new AnonymiserOptions(TestSupport.Key) { PatientIdentifierPath = "PID" }));
    }

    [Fact]
    public void Options_are_validated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnonymiserOptions(TestSupport.Key) { MaxDateShiftDays = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnonymiserOptions(TestSupport.Key) { MaxDateShiftDays = 40_000 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnonymiserOptions(TestSupport.Key) { MinimumLeakWordLength = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new NhsNumberRange(999_999_999L, 1_000_000_999L));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NhsNumberRange(9_000_000_000L, 9_000_000_010L));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NhsNumberRange(9_000_000_000L, 10_000_000_000L));
        Assert.Throws<ArgumentNullException>(() => new AnonymiserOptions(null!));
    }

    [Fact]
    public void Keys_must_be_long_enough_and_never_show()
    {
        Assert.Throws<ArgumentException>(() => AnonymisationKey.FromBytes(new byte[31]));
        Assert.Throws<ArgumentException>(() => AnonymisationKey.FromBase64("not base64!"));
        Assert.Throws<ArgumentException>(() => AnonymisationKey.FromBase64(Convert.ToBase64String(new byte[16])));
        var key = AnonymisationKey.FromBase64(Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
        Assert.Equal("AnonymisationKey(hidden)", key.ToString());
        Assert.Equal(Run(UkTestData(key), Rich).Output, Run(UkTestData(), Rich).Output);
        Assert.NotEqual(Run(UkTestData(AnonymisationKey.CreateRandom()), Rich).Output, Run(UkTestData(), Rich).Output);
    }

    [Fact]
    public void The_transform_step_anonymises_inside_a_transform()
    {
        var compiler = new TransformCompiler(customSteps: [new AnonymisationStep(UkTestData())]);
        var transform = compiler.Compile("""{"transform":"to-test-data","steps":[{"set":{"path":"MSH-5","value":"TESTENV"}},{"custom":{"name":"anonymise"}}]}""").Value!;
        using var message = Parse(Rich);

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        Assert.Equal("TESTENV", message.Get("MSH-5").Text);
        Assert.DoesNotContain("FAKENAME", message.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_leak_rejects_the_transform()
    {
        var compiler = new TransformCompiler(customSteps: [new AnonymisationStep(UkTestData(), "scrub")]);
        var transform = compiler.Compile("""{"transform":"to-test-data","steps":[{"set":{"path":"MSH-5","value":"TESTENV"}},{"custom":{"name":"scrub"}}]}""").Value!;
        using var message = Parse(LeakyMessage);
        var before = message.ToEr7String();

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Code == AnonymisationDiagnosticCodes.LeakDetected);
        Assert.Equal(before, message.ToEr7String());
    }

    [Fact]
    public void The_step_passes_on_a_warning()
    {
        var step = new AnonymisationStep(new Anonymiser(new AnonymisationProfile("d", [AnonymisationRule.ShiftDate("PID-7")]), new AnonymiserOptions(TestSupport.Key)));
        using var message = Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|1|P|2.5.1\rPID|1||X||N||BAD");

        var result = step.Execute(message, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(AnonymisationDiagnosticCodes.InvalidDate, result.Diagnostic!.Code);
        Assert.Equal("anonymise", step.Name);
        Assert.Throws<ArgumentException>(() => new AnonymisationStep(UkTestData(), " "));
    }
}
