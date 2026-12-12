using System.Text.RegularExpressions;
using Mender.Hl7.V2;

namespace Mender.Hl7.Testing.Tests;

public class SyntheticMessagesTests
{
    public static TheoryData<string> Messages => [.. SyntheticMessages.All];

    [Theory]
    [MemberData(nameof(Messages))]
    public void Every_synthetic_message_parses_without_errors_and_round_trips(string er7)
    {
        var result = Hl7V2Parser.Default.Parse(er7);
        Assert.True(result.IsSuccess);
        Assert.False(result.HasErrors);
        using var message = result.Value;
        Assert.Equal(er7, message.ToEr7String());
        Hl7Assert.RoundTripsExactly(er7);
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void Segments_end_with_carriage_returns_only(string er7)
    {
        Assert.EndsWith("\r", er7, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', er7);
    }

    [Fact]
    public void Synthetic_messages_cover_old_and_new_versions()
    {
        var versions = SyntheticMessages.All.Select(m => Hl7V2Parser.Default.Parse(m).Value!.Version.ToString()).ToHashSet();
        Assert.Contains("2.1", versions);
        Assert.Contains("2.3", versions);
        Assert.Contains("2.5.1", versions);
        Assert.Contains("2.9", versions);
    }

    [Fact]
    public void NHS_numbers_are_in_the_reserved_test_range()
    {
        // NHS numbers beginning 999 are never issued to patients.
        foreach (var er7 in SyntheticMessages.All.Append(SyntheticMessages.BatchFile))
        {
            foreach (Match m in Regex.Matches(er7, @"(?<![0-9])[0-9]{10}(?=\^\^\^NHS)"))
            {
                Assert.StartsWith("999", m.Value, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Batch_file_holds_two_messages()
    {
        var count = 0;
        await foreach (var item in Hl7V2Parser.Default.ParseBatchAsync(new StringReader(SyntheticMessages.BatchFile), cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.True(item.IsSuccess);
            item.Value.Dispose();
            count++;
        }

        Assert.Equal(2, count);
    }
}

public class Hl7AssertTests
{
    [Fact]
    public void RoundTripsExactly_fails_for_unparseable_text()
    {
        var ex = Assert.Throws<Hl7AssertException>(() => Hl7Assert.RoundTripsExactly("not hl7"));
        Assert.Contains("failed to parse", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RoundTripsExactly_reports_the_first_changed_character()
    {
        // Repair-free lenient parsing writes CR terminators, so LF input changes at the first terminator.
        var er7 = SyntheticMessages.OruR01V23.Replace('\r', '\n');
        var ex = Assert.Throws<Hl7AssertException>(() => Hl7Assert.RoundTripsExactly(er7));
        Assert.Contains($"character {er7.IndexOf('\n', StringComparison.Ordinal)}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Er7Equal_passes_for_the_same_text_and_reports_the_position_otherwise()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA08V21).Value!;
        Hl7Assert.Er7Equal(SyntheticMessages.AdtA08V21, message);
        var ex = Assert.Throws<Hl7AssertException>(() => Hl7Assert.Er7Equal("MSH|X", message));
        Assert.Contains("character 4", ex.Message, StringComparison.Ordinal);
        Assert.Contains("character 0", Assert.Throws<Hl7AssertException>(() => Hl7Assert.Er7Equal(string.Empty, message)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UntouchedSegmentsIdentical_ignores_listed_segments_only()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        message.Set("PID-5.1", "EDITED").EnsureSucceeded();
        var edited = message.ToEr7String();

        Hl7Assert.UntouchedSegmentsIdentical(SyntheticMessages.AdtA01V251, edited, "PID");
        var changed = Assert.Throws<Hl7AssertException>(() => Hl7Assert.UntouchedSegmentsIdentical(SyntheticMessages.AdtA01V251, edited));
        Assert.Contains("(PID) changed", changed.Message, StringComparison.Ordinal);

        var missing = Assert.Throws<Hl7AssertException>(() => Hl7Assert.UntouchedSegmentsIdentical(SyntheticMessages.AdtA01V251, "MSH|^~\\&|A\r"));
        Assert.Contains("untouched segments", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exception_constructors_keep_message_and_inner_exception()
    {
        Assert.NotNull(new Hl7AssertException().Message);
        var inner = new InvalidOperationException();
        var ex = new Hl7AssertException("m", inner);
        Assert.Equal("m", ex.Message);
        Assert.Same(inner, ex.InnerException);
    }
}

public class Hl7SnapshotTests
{
    [Fact]
    public void Snapshot_puts_one_segment_per_line_and_scrubs_MSH_7_and_MSH_10()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
        var text = Hl7Snapshot.ToText(message);
        var lines = text.Split('\n');
        Assert.Equal(6, lines.Length);
        Assert.Equal(string.Empty, lines[^1]);
        Assert.Equal(@"MSH|^~\&|LAB|LABFAC|EPR|HOSP|{MSH-7}||ORU^R01|{MSH-10}|P|2.3", lines[0]);
        Assert.Equal("PID|1||200002^^^LAB^MR||SAMPLE^JORDAN||19750615|F", lines[1]);
    }

    [Fact]
    public void Scrubbing_can_be_switched_off()
    {
        var text = Hl7Snapshot.ToText(SyntheticMessages.OruR01V23, new Hl7SnapshotOptions { ScrubVolatileHeaderFields = false });
        Assert.Equal(SyntheticMessages.OruR01V23.Replace('\r', '\n'), text);
    }

    [Fact]
    public void Custom_delimiters_and_batch_headers_are_scrubbed()
    {
        var custom = Hl7Snapshot.ToText(SyntheticMessages.CustomDelimiters);
        Assert.StartsWith("MSH!@#$%!APP!FAC!RAPP!RFAC!{MSH-7}!!ADT@A01!{MSH-10}!P!2.4\n", custom, StringComparison.Ordinal);

        var batch = Hl7Snapshot.ToText(SyntheticMessages.BatchFile);
        Assert.Contains(@"FHS|^~\&|BATCHAPP|BATCHFAC|||{MSH-7}", batch, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_header_fields_and_short_segments_are_left_alone()
    {
        Assert.Equal("MSH|^~\\&|A\nPID\n", Hl7Snapshot.ToText("MSH|^~\\&|A\r\nPID\n"));
        Assert.Equal(string.Empty, Hl7Snapshot.ToText(string.Empty));
    }
}

[Collection(nameof(GoldenFileCollection))]
public sealed class GoldenFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mender-golden-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Missing_golden_file_fails_and_writes_the_received_text()
    {
        var golden = Path.Combine(_dir, "a.txt");
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA08V21).Value!;
        var ex = Assert.Throws<Hl7AssertException>(() => Hl7Assert.MatchesGoldenFile(message, golden));
        Assert.Contains("does not exist", ex.Message, StringComparison.Ordinal);
        Assert.Equal(Hl7Snapshot.ToText(message), File.ReadAllText(golden + ".received"));
    }

    [Fact]
    public void Matching_golden_file_passes_and_removes_a_stale_received_file()
    {
        var golden = Path.Combine(_dir, "b.txt");
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA08V21).Value!;
        File.WriteAllText(golden, Hl7Snapshot.ToText(message).Replace("\n", "\r\n", StringComparison.Ordinal));
        File.WriteAllText(golden + ".received", "stale");
        Hl7Assert.MatchesGoldenFile(message, golden);
        Assert.False(File.Exists(golden + ".received"));
    }

    [Fact]
    public void Different_golden_file_fails_with_the_line_number()
    {
        var golden = Path.Combine(_dir, "c.txt");
        File.WriteAllText(golden, "MSH|same\nPID|old\n");
        var ex = Assert.Throws<Hl7AssertException>(() => Hl7Assert.MatchesGoldenFile("MSH|same\nPID|new\n", golden));
        Assert.Contains("line 2", ex.Message, StringComparison.Ordinal);
        Assert.Equal("MSH|same\nPID|new\n", File.ReadAllText(golden + ".received"));
    }

    [Fact]
    public void Accept_variable_writes_the_golden_file()
    {
        var golden = Path.Combine(_dir, "d.txt");
        Environment.SetEnvironmentVariable(Hl7Assert.AcceptGoldenFilesVariable, "1");
        try
        {
            Hl7Assert.MatchesGoldenFile("MSH|x\n", golden);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Hl7Assert.AcceptGoldenFilesVariable, null);
        }

        Assert.Equal("MSH|x\n", File.ReadAllText(golden));
        Hl7Assert.MatchesGoldenFile("MSH|x\n", golden);
    }
}

[CollectionDefinition(nameof(GoldenFileCollection), DisableParallelization = true)]
public sealed class GoldenFileCollection;
