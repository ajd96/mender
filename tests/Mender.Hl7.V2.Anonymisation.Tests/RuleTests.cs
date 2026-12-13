using Mender.Hl7.V2.Anonymisation.Internal;
using static Mender.Hl7.V2.Anonymisation.Tests.TestSupport;

namespace Mender.Hl7.V2.Anonymisation.Tests;

public sealed class RuleTests
{
    private const string Header = "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|C1|P|2.5.1\r";

    private static Hl7Message Apply(string pid, params AnonymisationRule[] rules) => Apply(pid, out _, rules);

    private static Hl7Message Apply(string segments, out AnonymisationResult result, params AnonymisationRule[] rules)
    {
        var message = Parse(Header + segments);
        result = new Anonymiser(new AnonymisationProfile("test", rules, removeZSegments: false), new AnonymiserOptions(TestSupport.Key)).Anonymise(message);
        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        return message;
    }

    [Fact]
    public void Pseudonyms_keep_the_shape_of_the_value()
    {
        using var message = Apply("PID|1||Ab-12/xY 9^^^HOSP", AnonymisationRule.Pseudonymise("PID-3.1"));
        var value = message.Get("PID-3.1").Text;

        Assert.Matches("^[A-Z][a-z]-[0-9]{2}/[a-z][A-Z] [0-9]$", value);
        Assert.NotEqual("Ab-12/xY 9", value);
        Assert.Equal("HOSP", message.Get("PID-3.4").Text);
    }

    [Fact]
    public void Pseudonyms_cover_every_repetition_and_escape_their_output()
    {
        using var message = Apply("PID|1||A&B~C\\T\\D", AnonymisationRule.Pseudonymise("PID-3"));

        Assert.Matches("^[A-Z]$", message.Get("PID-3[1].1.1").Text);
        Assert.Matches("^[A-Z]$", message.Get("PID-3[1].1.2").Text);
        Assert.Matches("^[A-Z]&[A-Z]$", message.Get("PID-3[2]").Text);
    }

    [Fact]
    public void Non_ascii_letters_and_digits_become_ascii_of_the_same_kind()
    {
        var pseudonyms = new Pseudonyms(TestSupport.Key, null);
        Assert.Matches("^[A-Z][a-z][0-9]$", pseudonyms.Pseudonymise("Éé٣"));
    }

    [Fact]
    public void Ten_digit_pseudonyms_have_an_invalid_check_digit_without_a_range()
    {
        var pseudonyms = new Pseudonyms(TestSupport.Key, null);
        for (var i = 0; i < 500; i++)
        {
            var value = pseudonyms.Pseudonymise((9_000_000_000L + (i * 7919L)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Matches("^[1-9][0-9]{9}$", value);
            Assert.False(Pseudonyms.IsValidNhsNumber(value), "Without a range, NHS-number-shaped pseudonyms must be invalid.");
        }
    }

    [Fact]
    public void Ten_digit_pseudonyms_come_from_the_configured_range_with_a_valid_check_digit()
    {
        var range = new NhsNumberRange(9_990_000_000L, 9_990_999_999L);
        var pseudonyms = new Pseudonyms(TestSupport.Key, range);
        var seen = new HashSet<string>();
        for (var i = 0; i < 500; i++)
        {
            var value = pseudonyms.Pseudonymise((4_000_000_000L + i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            var number = long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(number, range.First, range.Last);
            Assert.True(Pseudonyms.IsValidNhsNumber(value));
            seen.Add(value);
        }

        Assert.True(seen.Count > 490);
    }

    [Theory]
    [InlineData("943 476 5919", true)]
    [InlineData("9434765919", true)]
    [InlineData("9434765918", false)]
    [InlineData("123456789", false)]
    public void Check_digit_matches_the_published_example(string number, bool valid) =>
        Assert.Equal(valid, Pseudonyms.IsValidNhsNumber(number.Replace(" ", string.Empty, StringComparison.Ordinal)));

    [Theory]
    [InlineData("19800101", 8)]
    [InlineData("198001011230+0000", 17)]
    [InlineData("19800101123045.123", 18)]
    [InlineData("198001", 6)]
    [InlineData("1980", 4)]
    public void Shifted_dates_keep_their_precision_and_time(string date, int length)
    {
        using var message = Apply("PID|1||X||N||" + date, AnonymisationRule.ShiftDate("PID-7"));
        var shifted = message.Get("PID-7").Text;

        Assert.Equal(length, shifted.Length);
        Assert.Equal(date[Math.Min(8, date.Length)..], shifted[Math.Min(8, date.Length)..]);
        Assert.True(Values.TryShiftDate(shifted, 0, out _));
    }

    [Fact]
    public void A_ts_field_keeps_its_degree_of_precision_component()
    {
        using var message = Apply("PID|1||X||N||19800101^D", AnonymisationRule.ShiftDate("PID-7"));

        Assert.Equal("D", message.Get("PID-7.2").Text);
        Assert.NotEqual("19800101", message.Get("PID-7.1").Text);
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("19801301")]
    [InlineData("19800230")]
    [InlineData("19800")]
    public void A_value_that_is_not_a_date_is_cleared_with_a_warning(string value)
    {
        using var message = Apply("PID|1||X||N||" + value, out var result, AnonymisationRule.ShiftDate("PID-7"));

        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-7").State);
        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal(AnonymisationDiagnosticCodes.InvalidDate, warning.Code);
        Assert.DoesNotContain(value, warning.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Dates_without_a_patient_identifier_use_the_fallback_offset_and_warn()
    {
        using var message = Apply("PID|1||||N||19800101", out var result, AnonymisationRule.ShiftDate("PID-7"));

        Assert.NotEqual("19800101", message.Get("PID-7").Text);
        Assert.Equal(AnonymisationDiagnosticCodes.NoPatientIdentifier, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData("TE1 1ST", "TE1")]
    [InlineData("sw1a 1aa", "SW1A")]
    [InlineData("M11AE", "M1")]
    [InlineData("EC1A1BB", "EC1A")]
    public void Postcodes_become_their_outward_code(string postcode, string outward)
    {
        using var message = Apply("PID|1||X||||||||^^^^" + postcode, AnonymisationRule.Generalise("PID-11.5", GeneraliseMode.PostcodeToOutwardCode));

        Assert.Equal(outward, message.Get("PID-11.5").Text);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("NOT A POSTCODE")]
    [InlineData("1E1 1ST")]
    public void A_value_that_is_not_a_postcode_is_cleared_with_a_warning(string value)
    {
        using var message = Apply("PID|1||X||||||||^^^^" + value, out var result, AnonymisationRule.Generalise("PID-11.5", GeneraliseMode.PostcodeToOutwardCode));

        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-11.5").State);
        Assert.Equal(AnonymisationDiagnosticCodes.InvalidPostcode, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Dates_generalise_to_their_year()
    {
        using var message = Apply("PID|1||X||N||198001011230^D", out var result, AnonymisationRule.Generalise("PID-7", GeneraliseMode.DateToYear));

        Assert.Equal("1980", message.Get("PID-7.1").Text);
        Assert.Equal("D", message.Get("PID-7.2").Text);
        Assert.Equal("generalise-year PID-7", Assert.Single(result.RuleCounts).Rule);
    }

    [Fact]
    public void A_short_date_cannot_generalise_and_is_cleared()
    {
        using var message = Apply("PID|1||X||N||19", AnonymisationRule.Generalise("PID-7", GeneraliseMode.DateToYear));
        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-7").State);
    }

    [Fact]
    public void Redaction_replaces_each_non_empty_leaf_and_keeps_empty_and_null_ones()
    {
        using var message = Apply("PID|1||X||DOE^JOHN^^\"\"^A&B", AnonymisationRule.Redact("PID-5"));

        Assert.Equal("REDACTED^REDACTED^^\"\"^REDACTED&REDACTED", message.Get("PID-5").Raw);
    }

    [Fact]
    public void Redaction_text_can_be_chosen()
    {
        using var message = Apply("PID|1||X||DOE", AnonymisationRule.Redact("PID-5", "XXXX"));
        Assert.Equal("XXXX", message.Get("PID-5").Text);
    }

    [Fact]
    public void Dropping_a_field_removes_every_repetition()
    {
        using var message = Apply("PID|1||X||||||||||0100~0200^PRN|0300", out var result, AnonymisationRule.Drop("PID-13"), AnonymisationRule.Drop("PID-14[1]"));

        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-13").State);
        Assert.False(message.Get("PID-13[2]").Exists);
        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-14").State);
        Assert.EndsWith("|X|||||||||||", message.ToEr7String().Split('\r')[1], StringComparison.Ordinal);
        Assert.Equal(2, result.RuleCounts.Count);
    }

    [Fact]
    public void Dropping_a_component_clears_only_that_component()
    {
        using var message = Apply("PID|1||A^B^C~D^E", AnonymisationRule.Drop("PID-3.2"));

        Assert.Equal("A^^C~D", message.Get("PID-3[1]").Raw + "~" + message.Get("PID-3[2].1").Raw);
        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-3[2].2").State);
    }

    [Fact]
    public void Dropping_an_absent_field_changes_nothing()
    {
        using var message = Apply("PID|1||X", out var result, AnonymisationRule.Drop("PID-13"), AnonymisationRule.Drop("PID-3.4"));

        Assert.Empty(result.RuleCounts);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Conditions_select_segments_by_another_field()
    {
        using var message = Apply(
            "OBX|1|TX|||secret\rOBX|2|NM|||42\rOBX|3|ft|||more",
            out var result,
            AnonymisationRule.Drop("OBX-5").When("2", "TX", "FT"));

        Assert.Equal(Hl7ValueState.Empty, message.Get("OBX[1]-5").State);
        Assert.Equal("42", message.Get("OBX[2]-5").Text);
        Assert.Equal(Hl7ValueState.Empty, message.Get("OBX[3]-5").State);
        Assert.Equal(new AnonymisationRuleCount("drop OBX-5", 2), Assert.Single(result.RuleCounts));
    }

    [Fact]
    public void Segment_rules_remove_every_occurrence()
    {
        using var message = Apply("PID|1||X\rNTE|1||a\rNTE|2||b", out var result, AnonymisationRule.DropSegment("NTE"));

        Assert.Empty(message.FindSegments("NTE"));
        Assert.Equal(2, result.SegmentsRemoved);
        Assert.Equal("drop NTE", Assert.Single(result.RuleCounts).Rule);
    }

    [Fact]
    public void Indexed_paths_apply_to_one_occurrence()
    {
        using var message = Apply("NTE|1||a\rNTE|2||b", AnonymisationRule.Redact("NTE[2]-3"));

        Assert.Equal("a", message.Get("NTE[1]-3").Text);
        Assert.Equal("REDACTED", message.Get("NTE[2]-3").Text);
    }

    [Fact]
    public void Rule_labels_name_action_and_path()
    {
        Assert.Equal("pseudonymise PID-3.1", AnonymisationRule.Pseudonymise("PID-3.1").Label);
        Assert.Equal("redact PID-5", AnonymisationRule.Redact("PID-5").ToString());
        Assert.Equal("drop PID-13", AnonymisationRule.Drop("PID-13").Label);
        Assert.Equal("shiftDate PID-7", AnonymisationRule.ShiftDate("PID-7").Label);
        Assert.Equal("generalise-postcode PID-11.5", AnonymisationRule.Generalise("PID-11.5", GeneraliseMode.PostcodeToOutwardCode).Label);
        Assert.Equal(LeakCategory.Postcode, AnonymisationRule.Generalise("PID-11.5", GeneraliseMode.PostcodeToOutwardCode).LeakCategory);
        Assert.Equal(LeakCategory.Name, AnonymisationRule.Redact("PID-5").WithLeakCategory(LeakCategory.Name).LeakCategory);
    }

    [Theory]
    [InlineData("PID")]
    [InlineData("not a path")]
    [InlineData("MSH-2")]
    [InlineData("PID-3[+]")]
    public void Invalid_rule_paths_are_refused(string path) =>
        Assert.Throws<ArgumentException>(() => AnonymisationRule.Pseudonymise(path));

    [Fact]
    public void Invalid_rule_arguments_are_refused()
    {
        Assert.Throws<ArgumentException>(() => AnonymisationRule.DropSegment("MSH"));
        Assert.Throws<ArgumentException>(() => AnonymisationRule.DropSegment("bad"));
        Assert.Throws<ArgumentException>(() => AnonymisationRule.Redact("PID-5", string.Empty));
        Assert.Throws<ArgumentException>(() => AnonymisationRule.Redact("PID-5", "a\rb"));
        Assert.Throws<ArgumentException>(() => AnonymisationRule.Drop("OBX-5").When("2"));
        Assert.Throws<ArgumentException>(() => AnonymisationRule.Drop("OBX-5").When("[*]", "TX"));
        Assert.Throws<ArgumentException>(() => new AnonymisationProfile(" ", []));
        Assert.Throws<ArgumentException>(() => new AnonymisationProfile("p", [null!]));
    }
}
