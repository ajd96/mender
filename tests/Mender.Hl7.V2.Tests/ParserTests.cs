using System.Text;
using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

public class ParserTests
{
    public static TheoryData<string> Synthetic()
    {
        var data = new TheoryData<string>();
        foreach (var m in SyntheticMessages.All)
        {
            data.Add(m);
        }

        return data;
    }

    public static TheoryData<string> Corpus() => TestSupport.CorpusFiles();

    [Theory]
    [MemberData(nameof(Synthetic))]
    public void Unedited_messages_round_trip_byte_identical(string er7)
    {
        Hl7Assert.RoundTripsExactly(er7);
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void Every_corpus_file_round_trips_byte_identical(string file)
    {
        var bytes = TestSupport.ReadCorpus(file);
        var result = Hl7V2Parser.Default.Parse(bytes.AsSpan());
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        using var message = result.Value;
        var encoding = Hl7CharacterSets.ResolveForMessage(message) ?? Encoding.UTF8;
        Assert.Equal(bytes, encoding.GetBytes(message.ToEr7String()));
    }

    [Fact]
    public void Corpus_covers_all_fifteen_versions()
    {
        var versions = new HashSet<string>();
        foreach (var file in TestSupport.CorpusFileList())
        {
            using var m = Hl7V2Parser.Default.Parse(TestSupport.ReadCorpus(file).AsSpan()).Value!;
            versions.Add(m.Version.Value);
        }

        foreach (var v in Hl7Version.Supported)
        {
            Assert.Contains(v.Value, versions);
        }
    }

    [Theory]
    [InlineData("2.5.1")]
    [InlineData("2.1")]
    [InlineData("2.9")]
    public void Version_comes_from_MSH_12(string version)
    {
        var er7 = version switch
        {
            "2.5.1" => SyntheticMessages.AdtA01V251,
            "2.1" => SyntheticMessages.AdtA08V21,
            _ => SyntheticMessages.AdtA01V29,
        };
        using var m = TestSupport.Parse(er7);
        Assert.Equal(new Hl7Version(version), m.Version);
        Assert.True(m.Version.IsSupported);
    }

    [Fact]
    public void Truncation_character_is_read_from_MSH_2()
    {
        using var m = TestSupport.Parse(SyntheticMessages.AdtA01V29);
        Assert.Equal('#', m.Delimiters.Truncation);
        Assert.Equal(@"^~\&#", m.Get("MSH-2").Raw);
    }

    [Fact]
    public void Custom_delimiters_are_honoured()
    {
        using var m = TestSupport.Parse(SyntheticMessages.CustomDelimiters);
        Assert.Equal('!', m.Delimiters.Field);
        Assert.Equal("500005", m.Get("PID-3.1").Text);
        Assert.Equal("HOSP", m.Get("PID-3.4").Text);
        Assert.Equal("ADT@A01", m.MessageType);
    }

    [Fact]
    public void Lenient_mode_accepts_LF_and_CRLF_and_writes_CR()
    {
        var crlf = SyntheticMessages.OruR01V23.Replace("\r", "\r\n", StringComparison.Ordinal);
        var result = Hl7V2Parser.Default.Parse(crlf);
        Assert.True(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.NonStandardTerminator);
        using var m = result.Value;
        Assert.Equal(SyntheticMessages.OruR01V23, m.ToEr7String());
    }

    [Fact]
    public void Strict_mode_rejects_LF_terminators()
    {
        var lf = SyntheticMessages.OruR01V23.Replace("\r", "\n", StringComparison.Ordinal);
        var result = Hl7V2Parser.Default.Parse(lf, new Hl7ParseOptions { Mode = ParseMode.Strict });
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.NonStandardTerminator);
    }

    [Fact]
    public void Leading_whitespace_is_a_warning_in_lenient_mode_and_an_error_in_strict_mode()
    {
        var text = "\r\n  " + SyntheticMessages.OruR01V23;
        Assert.True(Hl7V2Parser.Default.Parse(text).IsSuccess);
        Assert.False(Hl7V2Parser.Default.Parse(text, new Hl7ParseOptions { Mode = ParseMode.Strict }).IsSuccess);
    }

    [Fact]
    public void Junk_before_MSH_is_skipped_in_lenient_mode()
    {
        var result = Hl7V2Parser.Default.Parse("garbage line\r" + SyntheticMessages.OruR01V23);
        Assert.True(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.LeadingContentSkipped);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PID|1||123")]
    [InlineData("MSH|^^\\&|A")]
    [InlineData("MSH|")]
    public void Invalid_input_fails_with_diagnostics(string text)
    {
        var result = Hl7V2Parser.Default.Parse(text);
        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Limits_reject_oversized_input()
    {
        var options = new Hl7ParseOptions { Limits = new ParserLimits { MaxSegments = 2 } };
        var result = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251, options);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.TooManySegments);

        var fields = new Hl7ParseOptions { Limits = new ParserLimits { MaxFieldsPerSegment = 5 } };
        Assert.False(Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251, fields).IsSuccess);

        var length = new Hl7ParseOptions { Limits = new ParserLimits { MaxMessageLength = 20 } };
        Assert.False(Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251, length).IsSuccess);
    }

    [Fact]
    public void Missing_version_is_a_warning()
    {
        var result = Hl7V2Parser.Default.Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P\rPID|1\r");
        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Version.IsUnknown);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.MissingVersion);
    }

    [Fact]
    public void Bytes_are_decoded_with_the_MSH_18_character_set()
    {
        var bytes = TestSupport.ReadCorpus(Path.Combine("charset", "latin1.hl7"));
        using var m = Hl7V2Parser.Default.Parse(bytes.AsSpan()).Value!;
        Assert.Equal("DUPRÉ", m.Get("PID-5.1").Text);
        Assert.Equal(bytes, m.ToBytes());
    }

    [Fact]
    public void Utf8_byte_order_mark_is_accepted()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(SyntheticMessages.OruR01V23)).ToArray();
        using var m = Hl7V2Parser.Default.Parse(bytes.AsSpan()).Value!;
        Assert.Equal("LAB00042", m.ControlId);
    }

    [Fact]
    public void Unknown_character_set_falls_back_with_a_warning()
    {
        var text = "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P|2.5.1|||||GBR|NOT A CHARSET\rPID|1\r";
        var result = Hl7V2Parser.Default.Parse(Encoding.ASCII.GetBytes(text).AsSpan());
        Assert.True(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.UnknownCharacterSet);
    }

    [Fact]
    public void Multi_segment_byte_sequences_parse_like_contiguous_bytes()
    {
        var bytes = Encoding.UTF8.GetBytes(SyntheticMessages.AdtA01V251);
        using var m = Hl7V2Parser.Default.Parse(TestSupport.Fragment(bytes, 7)).Value!;
        Assert.Equal(SyntheticMessages.AdtA01V251, m.ToEr7String());
    }

    [Fact]
    public void Repair_mode_normalises_line_endings_and_trailing_separators()
    {
        var messy = "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P|2.5.1\r\nPID|1||123|||   \nPV1|1||\n";
        using var m = Hl7V2Parser.Default.Parse(messy, new Hl7ParseOptions { Mode = ParseMode.Repair }).Value!;
        Assert.Equal("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P|2.5.1\rPID|1||123\rPV1|1\r", m.ToEr7String());
    }

    [Fact]
    public void Invalid_segment_ids_are_kept_in_lenient_mode()
    {
        var text = "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P|2.5.1\rpid|lower case\rPID|1\r";
        var result = Hl7V2Parser.Default.Parse(text);
        Assert.True(result.IsSuccess);
        using var m = result.Value;
        Assert.Equal(text, m.ToEr7String());
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.InvalidSegmentId);
    }

    [Fact]
    public void Message_without_final_terminator_round_trips()
    {
        var text = SyntheticMessages.OruR01V23.TrimEnd('\r');
        Hl7Assert.RoundTripsExactly(text);
    }

    [Fact]
    public void ToString_is_a_PHI_free_summary()
    {
        using var m = TestSupport.Adt();
        Assert.Equal("ADT^A01^ADT_A01 v2.5.1 [7 segments]", m.ToString());
    }
}
