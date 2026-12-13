using Mender.Hl7.Testing;
using static Mender.Hl7.V2.Anonymisation.Tests.TestSupport;

namespace Mender.Hl7.V2.Anonymisation.Tests;

/// <summary>WP-4.8 acceptance: the leak test over the full synthetic corpus.</summary>
public sealed class LeakTests
{
    /// <summary>Every invented personal value in <see cref="TestSupport.Rich"/>, checked independently of the leak check.</summary>
    private static readonly string[] RichSecrets =
    [
        "EXT4242", "100001", "9990000018", "ALT7777", "FAKENAME", "MORGAN", "MAIDENNAME", "19800101", "ALIASNAME", "ROBIN",
        "INVENTED", "FAKETON", "FAKESHIRE", "TE1 1ST", "01000000001", "07000000002", "01000000003", "ACC9876", "SSN55555",
        "MOTHERID1", "BIRTHVILLE", "200002", "OLDACC1", "OLDPID1", "PRIORNAME", "KINNAME", "JESSIE", "KINTOWN", "TE2 2ND",
        "01000000004", "01000000005", "19820303", "GUAR123", "GUARNAME", "GUARTOWN", "01000000006", "01000000007", "19600606",
        "GSSN999", "INSUREDNAME", "19700707", "INSTOWN", "POLICY8888", "EMPID1", "IN2SSN11", "MEDICARE22", "MEDICAIDNAME",
        "MEDICAID33", "Free text", "Formatted text", "told nurse", "LOCAL-EXTENSION", "SAFE-CODE", "20240510",
    ];

    [Fact]
    public void Rich_message_keeps_no_personal_value()
    {
        var (output, result) = Run(UkTestData(), Rich);

        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        Assert.Empty(result.Leaks);
        foreach (var secret in RichSecrets)
        {
            Assert.DoesNotContain(secret, output, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Rich_message_keeps_its_structure_and_clinical_content()
    {
        var (output, _) = Run(UkTestData(), Rich);
        using var message = Parse(output);

        Assert.Equal("RICH0001", message.ControlId);
        Assert.Equal("135", message.Get("OBX[2]-5").Text);
        Assert.Equal("TE1", message.Get("PID-11.5").Text);
        Assert.Equal("GBR", message.Get("PID-11.6").Text);
        Assert.Equal("REDACTED", message.Get("PID-5.1").Text);
        Assert.Equal("HOSP", message.Get("PID-3.4").Text);
        Assert.Equal("MR", message.Get("PID-3.5").Text);
        Assert.Equal(6, message.Get("PID-3.1").Text.Length);
        Assert.Equal("D001", message.Get("PV1-7.1").Text); // staff are kept unless asked
        Assert.False(message.TryGetSegment("ZPI", 1, out _));
        Assert.Equal(3, message.FindSegments("OBX").Count);
    }

    [Theory]
    [MemberData(nameof(SyntheticIndexes), MemberType = typeof(TestSupport))]
    public void Synthetic_messages_pass_the_leak_check(int index)
    {
        var er7 = SyntheticMessages.All[index];
        var (output, result) = Run(UkTestData(), er7);

        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        AssertNoOriginals(er7, output);
    }

    [Fact]
    public void Every_message_of_a_batch_passes_the_leak_check()
    {
        var anonymiser = UkTestData();
        foreach (var part in SyntheticMessages.BatchFile.Split("MSH|")[1..])
        {
            var er7 = "MSH|" + part[..(part.IndexOf("\rBTS", StringComparison.Ordinal) is var end and >= 0 ? end : part.Length)];
            var (output, result) = Run(anonymiser, er7);
            Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
            AssertNoOriginals(er7, output);
        }
    }

    [Theory]
    [MemberData(nameof(CorpusFiles), MemberType = typeof(TestSupport))]
    public void Corpus_files_pass_the_leak_check(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(CorpusDirectory, file));
        using var message = ParseBytes(bytes);
        var before = message.ToEr7String();

        var result = UkTestData().Anonymise(message);

        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        var output = message.ToEr7String();
        AssertNoOriginals(before, output);
        Assert.DoesNotContain("ZXT", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Line two", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Staff_are_pseudonymised_when_asked()
    {
        var (output, result) = Run(UkTestData(profile: new UkTestDataOptions { PseudonymiseStaff = true }), Rich);
        using var message = Parse(output);

        Assert.True(result.Succeeded);
        Assert.NotEqual("D001", message.Get("PV1-7.1").Text);
        Assert.Matches("^[A-Z][0-9]{3}$", message.Get("PV1-7.1").Text);
        Assert.Equal("REDACTED", message.Get("PV1-7.2").Text);
        Assert.DoesNotContain("ADMITNAME", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Allow_listed_z_segments_are_kept()
    {
        var (output, _) = Run(UkTestData(profile: new UkTestDataOptions { AllowedZSegments = ["ZAL"] }), Rich);

        Assert.Contains("ZAL|1|SAFE-CODE", output, StringComparison.Ordinal);
        Assert.DoesNotContain("ZPI", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// The PID values the profile removes must not appear in the output: identifiers, name words, the
    /// full postcode and the date of birth. Read with a separate parse, not with the anonymiser's own code.
    /// </summary>
    private static void AssertNoOriginals(string input, string output)
    {
        using var original = Parse(input);
        if (!original.TryGetSegment("PID", 1, out var pid))
        {
            return;
        }

        var outputWords = Words(output).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var secrets = new List<string>();
        foreach (var path in new[] { "3[1].1", "3[2].1", "2.1", "4.1", "5.1", "5.2", "6.1", "9.1" })
        {
            secrets.AddRange(Words(original.Get(pid, path).Text).Where(w => w.Length >= 3));
        }

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, outputWords);
        }

        // Address lines are checked whole: their words ("TEST", "ROAD") can rightly appear elsewhere.
        foreach (var line in new[] { "11.1", "11.3" })
        {
            var text = original.Get(pid, line).Text;
            if (text.Length > 0)
            {
                Assert.DoesNotContain(text, output, StringComparison.OrdinalIgnoreCase);
            }
        }

        var postcode = original.Get(pid, "11.5").Text;
        if (postcode.Length > 0)
        {
            Assert.DoesNotContain(postcode, output, StringComparison.OrdinalIgnoreCase);
        }

        var dob = original.Get(pid, "7.1").Text;
        if (dob.Length >= 8)
        {
            Assert.DoesNotContain(dob[..8], output, StringComparison.Ordinal);
        }
    }
}
