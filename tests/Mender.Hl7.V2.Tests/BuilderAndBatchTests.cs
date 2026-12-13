using System.Text;
using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

public class BuilderTests
{
    private static readonly DateTimeOffset Noon = new(2024, 5, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_builds_MSH_and_appends_missing_segments()
    {
        using var m = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A08^ADT_A01", controlId: "CTRL1", timestamp: Noon)
            .Set("MSH-3", "EPR")
            .Set("PID-3[1].1", "123456")
            .Build();

        Assert.Equal("MSH|^~\\&|EPR||||20240501120000+0000||ADT^A08^ADT_A01|CTRL1|P|2.5.1\rPID|||123456\r", m.ToEr7String());
        Assert.False(m.IsModified);
        Assert.Empty(m.Changes);
        Assert.Equal(Hl7Version.V251, m.Version);
    }

    [Fact]
    public void Builder_uses_custom_delimiters()
    {
        using var m = Hl7MessageBuilder.Create(
                Hl7Version.V24,
                "ADT^A01",
                controlId: "C1",
                delimiters: new EncodingCharacters('!', '@', '#', '$', '%'),
                timestamp: Noon)
            .AddSegment("PID", pid => pid.Set("5.1", "NAME@WITH@AT"))
            .Build();

        Assert.Equal("ADT@A01", m.MessageType);
        Assert.Equal("NAME@WITH@AT", m.Get("PID-5.1").Text);
    }

    [Fact]
    public void Builder_cannot_be_reused_after_Build()
    {
        var builder = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A01");
        using var m = builder.Build();
        Assert.Throws<InvalidOperationException>(() => builder.Set("MSH-3", "X"));
    }

    [Fact]
    public void Builder_throws_on_rejected_edits()
    {
        var builder = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A01");
        Assert.Throws<InvalidOperationException>(() => builder.Set("PID-5.1", "\"\""));
    }

    [Fact]
    public void New_control_ids_are_twenty_characters()
    {
        Assert.Equal(20, Hl7MessageBuilder.NewControlId().Length);
    }
}

public class BatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Batch_files_yield_each_message_and_skip_envelopes()
    {
        var results = new List<Result<Hl7Message>>();
        await foreach (var r in Hl7V2Parser.Default.ParseBatchAsync(new StringReader(SyntheticMessages.BatchFile), cancellationToken: Ct))
        {
            results.Add(r);
        }

        Assert.Equal(2, results.Count);
        Assert.Equal(new[] { "B0001", "B0002" }, results.Select(r => r.Value!.ControlId));
        foreach (var r in results)
        {
            r.Value!.Dispose();
        }
    }

    [Fact]
    public async Task Streams_and_LF_line_endings_are_supported()
    {
        var text = SyntheticMessages.BatchFile.Replace("\r", "\n", StringComparison.Ordinal);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var count = 0;
        await foreach (var r in Hl7V2Parser.Default.ParseBatchAsync(stream, cancellationToken: Ct))
        {
            Assert.True(r.IsSuccess);
            r.Value.Dispose();
            count++;
        }

        Assert.Equal(2, count);
    }

    [Fact]
    public async Task Segments_before_the_first_MSH_are_reported()
    {
        var text = "PID|1|ORPHAN\r" + SyntheticMessages.OruR01V23;
        var results = new List<Result<Hl7Message>>();
        await foreach (var r in Hl7V2Parser.Default.ParseBatchAsync(new StringReader(text), cancellationToken: Ct))
        {
            results.Add(r);
        }

        Assert.Equal(2, results.Count);
        Assert.False(results[0].IsSuccess);
        Assert.True(results[1].IsSuccess);
        results[1].Value!.Dispose();
    }

    [Fact]
    public async Task Oversized_messages_are_skipped_and_the_batch_continues()
    {
        var big = "MSH|^~\\&|A|B|C|D|1||ADT^A01|BIG|P|2.5.1\r" + "NTE|" + new string('x', 5_000) + "\r";
        var text = big + SyntheticMessages.OruR01V23;
        var options = new Hl7ParseOptions { Limits = new ParserLimits { MaxMessageLength = 1_000 } };
        var results = new List<Result<Hl7Message>>();
        await foreach (var r in Hl7V2Parser.Default.ParseBatchAsync(new StringReader(text), options, Ct))
        {
            results.Add(r);
        }

        Assert.Contains(results, r => !r.IsSuccess && r.Diagnostics.Any(d => d.Code == Hl7V2DiagnosticCodes.MessageTooLarge));
        var ok = Assert.Single(results, r => r.IsSuccess);
        Assert.Equal("LAB00042", ok.Value!.ControlId);
        ok.Value.Dispose();
    }
}

public class DataTypeTests
{
    [Theory]
    [InlineData("2024", Hl7DateTimePrecision.Year)]
    [InlineData("202405", Hl7DateTimePrecision.Month)]
    [InlineData("20240501", Hl7DateTimePrecision.Day)]
    [InlineData("2024050112", Hl7DateTimePrecision.Hour)]
    [InlineData("202405011230", Hl7DateTimePrecision.Minute)]
    [InlineData("20240501123045", Hl7DateTimePrecision.Second)]
    [InlineData("20240501123045.1234+0100", Hl7DateTimePrecision.FractionalSecond)]
    [InlineData("20240501123045-0500", Hl7DateTimePrecision.Second)]
    public void DateTime_keeps_precision_and_round_trips(string text, Hl7DateTimePrecision precision)
    {
        Assert.True(Hl7DateTime.TryParse(text, out var value));
        Assert.Equal(precision, value.Precision);
        Assert.Equal(text, value.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("2024-05-01")]
    [InlineData("20241301")]
    [InlineData("20240230")]
    [InlineData("2024050112304")]
    [InlineData("20240501+01")]
    [InlineData("20240501.12")]
    public void Invalid_dates_are_rejected(string text)
    {
        Assert.False(Hl7DateTime.TryParse(text, out _));
    }

    [Fact]
    public void DateTime_converts_to_DateTimeOffset()
    {
        var value = Hl7DateTime.Parse("20240501123000+0100");
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 12, 30, 0, TimeSpan.FromHours(1)), value.ToDateTimeOffset());
        Assert.Equal(TimeSpan.FromHours(1), value.Offset);
    }

    [Fact]
    public void DateTime_is_created_from_DateTimeOffset()
    {
        var value = Hl7DateTime.FromDateTimeOffset(new DateTimeOffset(2024, 5, 1, 8, 5, 9, TimeSpan.FromHours(-5)));
        Assert.Equal("20240501080509-0500", value.ToString());
        Assert.Equal("20240501", new Hl7DateTime(2024, 5, 1).ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Hl7DateTime(2024, 2, 30));
    }

    [Theory]
    [InlineData("1.50", "1.50")]
    [InlineData("-3", "-3")]
    [InlineData("+2.5", "2.5")]
    [InlineData(" 42 ", "42")]
    public void Numeric_values_parse_with_invariant_culture(string text, string formatted)
    {
        Assert.True(Hl7Numeric.TryParse(text, out var value));
        Assert.Equal(formatted, Hl7Numeric.Format(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1e5")]
    [InlineData("1,000")]
    [InlineData("abc")]
    public void Invalid_numbers_are_rejected(string text)
    {
        Assert.False(Hl7Numeric.TryParse(text, out _));
    }
}

public class CharacterSetTests
{
    [Theory]
    [InlineData("ASCII", "us-ascii")]
    [InlineData("8859/1", "iso-8859-1")]
    [InlineData("ISO IR100", "iso-8859-1")]
    [InlineData("UNICODE UTF-8", "utf-8")]
    [InlineData("UNICODE UTF-16", "utf-16")]
    public void Known_names_map_to_encodings(string msh18, string webName)
    {
        Assert.True(Hl7CharacterSets.TryGetEncoding(msh18, out var encoding));
        Assert.Equal(webName, encoding.WebName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NOT A CHARSET")]
    public void Unknown_names_are_rejected(string? msh18)
    {
        Assert.False(Hl7CharacterSets.TryGetEncoding(msh18, out _));
    }

    [Fact]
    public void ReadMsh18_finds_the_first_character_set()
    {
        var bytes = Encoding.ASCII.GetBytes("MSH|^~\\&|A|B|C|D|1||ADT^A01|X|P|2.5.1|||||GBR|8859/1~UNICODE UTF-8\rPID|1\r");
        Assert.Equal("8859/1", Hl7CharacterSets.ReadMsh18(bytes));
        Assert.Null(Hl7CharacterSets.ReadMsh18(Encoding.ASCII.GetBytes("MSH|^~\\&|A\r")));
    }

    [Theory]
    [InlineData("MSH")]
    [InlineData("MSH\r")]
    [InlineData("XX|MSH\nPID|1")]
    public void ReadMsh18_without_a_field_separator_finds_nothing(string text) =>
        Assert.Null(Hl7CharacterSets.ReadMsh18(Encoding.ASCII.GetBytes(text)));

    [Fact]
    public void Nightly_fuzz_er7_crash_returns_a_result_instead_of_throwing()
    {
        // Found by the er7 fuzz target on 2026-12-13: "MSH" directly before a line end.
        var bytes = Convert.FromBase64String("TVN8SF5cJn58QXz/////Dwz/BwAAAAAAAAAA////////////TVNIDVBJRHwxfHxYODAwMDEzTl5eSE9TUF5NUn40NV5eXkFMVF5QSXx8Q3xeflwmfEF8QnxDfER8MjAyCjQwNTAxCjExOTk+////Pj4=");
        var result = Hl7V2Parser.Default.Parse(bytes.AsSpan());
        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
    }
}
