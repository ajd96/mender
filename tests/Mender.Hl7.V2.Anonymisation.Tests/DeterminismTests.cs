using Mender.Hl7.Testing;
using static Mender.Hl7.V2.Anonymisation.Tests.TestSupport;

namespace Mender.Hl7.V2.Anonymisation.Tests;

/// <summary>WP-4.8 acceptance: determinism and linkage.</summary>
public sealed class DeterminismTests
{
    [Fact]
    public void Same_key_gives_the_same_output()
    {
        var first = Run(UkTestData(), Rich).Output;
        var second = Run(UkTestData(AnonymisationKey.FromBytes(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray())), Rich).Output;

        Assert.Equal(first, second);
    }

    [Fact]
    public void Different_keys_give_different_pseudonyms_and_offsets()
    {
        using var a = Parse(Run(UkTestData(), Rich).Output);
        using var b = Parse(Run(UkTestData(OtherKey), Rich).Output);

        Assert.NotEqual(a.Get("PID-3.1").Text, b.Get("PID-3.1").Text);
        Assert.NotEqual(a.Get("PID-7.1").Text, b.Get("PID-7.1").Text);
    }

    [Fact]
    public void Records_still_link_across_messages()
    {
        // The same patient in two different messages gets the same pseudonym and the same date offset.
        const string other = "MSH|^~\\&|LAB|LABFAC|EPR|HOSP|20240601083000||ORU^R01|LAB1|P|2.5.1\rPID|1||100001^^^HOSP^MR||OTHER^NAME||19800101";
        var anonymiser = UkTestData();
        using var a = Parse(Run(anonymiser, Rich).Output);
        using var b = Parse(Run(anonymiser, other).Output);

        Assert.Equal(a.Get("PID-3.1").Text, b.Get("PID-3.1").Text);
        Assert.Equal(a.Get("PID-7.1").Text[..8], b.Get("PID-7.1").Text);
    }

    [Fact]
    public void A_merge_links_to_the_prior_identifier()
    {
        // MRG-1 holds the prior PID-3: after anonymisation it equals the pseudonym that message gave PID-3.
        const string prior = "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|P1|P|2.5.1\rPID|1||200002^^^HOSP^MR||X^Y";
        var anonymiser = UkTestData();
        using var merge = Parse(Run(anonymiser, Rich).Output);
        using var earlier = Parse(Run(anonymiser, prior).Output);

        Assert.Equal(earlier.Get("PID-3.1").Text, merge.Get("MRG-1.1").Text);
    }

    [Fact]
    public void Dates_of_one_patient_move_together()
    {
        using var output = Parse(Run(UkTestData(), Rich).Output);

        var dobShift = DayShift("19800101", output.Get("PID-7.1").Text);
        var deathShift = DayShift("20240401", output.Get("PID-29.1").Text);
        var kinShift = DayShift("19820303", output.Get("NK1-16.1").Text);
        var admitShift = DayShift("20240501", output.Get("PV1-44.1").Text);
        var dischargeShift = DayShift("20240510", output.Get("PV1-45.1").Text);

        Assert.NotEqual(0, dobShift);
        Assert.InRange(Math.Abs(dobShift), 1, 365);
        Assert.Equal(dobShift, deathShift);
        Assert.Equal(dobShift, kinShift);
        Assert.Equal(dobShift, admitShift);
        Assert.Equal(dobShift, dischargeShift);
    }

    [Fact]
    public void Offsets_are_nonzero_and_within_the_limit_for_many_patients()
    {
        var anonymiser = new Anonymiser(
            new AnonymisationProfile("dates", [AnonymisationRule.ShiftDate("PID-7")]),
            new AnonymiserOptions(TestSupport.Key) { MaxDateShiftDays = 3 });
        var seen = new HashSet<int>();
        for (var i = 0; i < 200; i++)
        {
            var (output, _) = Run(anonymiser, $"MSH|^~\\&|A|B|C|D|20240101||ADT^A01|{i}|P|2.5.1\rPID|1||P{i}||X||20000301");
            using var message = Parse(output);
            var shift = DayShift("20000301", message.Get("PID-7").Text);
            Assert.InRange(Math.Abs(shift), 1, 3);
            seen.Add(shift);
        }

        Assert.Equal(6, seen.Count);
    }

    [Fact]
    public void Running_twice_on_the_synthetic_corpus_is_stable()
    {
        var anonymiser = UkTestData();
        foreach (var er7 in SyntheticMessages.All)
        {
            Assert.Equal(Run(anonymiser, er7).Output, Run(anonymiser, er7).Output);
        }
    }

    private static int DayShift(string before, string after) =>
        (DateOnly.ParseExact(after[..8], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture).DayNumber -
         DateOnly.ParseExact(before, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture).DayNumber);
}
