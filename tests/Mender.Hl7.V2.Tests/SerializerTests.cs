using System.Buffers;
using System.Text;
using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

/// <summary>WP-1.4 acceptance: round-trip and write-option tests for the ER7 serializer.</summary>
public class SerializerTests
{
    [Fact]
    public void Segment_terminator_option_changes_only_the_terminators()
    {
        using var m = TestSupport.Parse(SyntheticMessages.OruR01V23);
        var crlf = m.ToEr7String(new Er7WriteOptions { SegmentTerminator = "\r\n" });
        Assert.Equal(SyntheticMessages.OruR01V23.Replace("\r", "\r\n", StringComparison.Ordinal), crlf);

        // Lenient parsing reads it back to the same message.
        using var again = TestSupport.Parse(crlf);
        Assert.Equal(SyntheticMessages.OruR01V23, again.ToEr7String());
    }

    [Fact]
    public void Last_segment_terminator_follows_the_input_unless_set()
    {
        var unterminated = SyntheticMessages.OruR01V23.TrimEnd('\r');
        using var m = TestSupport.Parse(unterminated);
        Assert.Equal(unterminated, m.ToEr7String());
        Assert.Equal(SyntheticMessages.OruR01V23, m.ToEr7String(new Er7WriteOptions { TerminateLastSegment = true }));

        using var terminated = TestSupport.Parse(SyntheticMessages.OruR01V23);
        Assert.Equal(unterminated, terminated.ToEr7String(new Er7WriteOptions { TerminateLastSegment = false }));
    }

    [Fact]
    public void Structural_edits_terminate_the_last_segment()
    {
        using var m = TestSupport.Parse(SyntheticMessages.OruR01V23.TrimEnd('\r'));
        m.AddSegment("ZZZ").Set("1", "X");
        Assert.EndsWith("ZZZ|X\r", m.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public void Buffer_and_text_writers_get_the_same_text_as_ToEr7String()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.1", "EDITED|NAME").EnsureSucceeded();
        var expected = m.ToEr7String();

        var buffer = new ArrayBufferWriter<char>();
        m.WriteTo(buffer);
        Assert.Equal(expected, new string(buffer.WrittenSpan));

        using var text = new StringWriter();
        m.WriteTo(text, new Er7WriteOptions { SegmentTerminator = "\n" });
        Assert.Equal(expected.Replace('\r', '\n'), text.ToString());
    }

    [Fact]
    public void ToBytes_uses_MSH_18_or_an_explicit_encoding()
    {
        var latin1 = File.ReadAllBytes(Path.Combine(TestSupport.CorpusDirectory, "charset", "latin1.hl7"));
        using var m = Hl7V2Parser.Default.Parse(latin1.AsSpan()).Value!;
        Assert.Equal(latin1, m.ToBytes());

        var utf8 = m.ToBytes(Encoding.UTF8);
        Assert.Equal(m.ToEr7String(), Encoding.UTF8.GetString(utf8));
        Assert.True(utf8.Length > latin1.Length, "Non-ASCII text takes more bytes in UTF-8.");
    }

    [Fact]
    public void Writing_a_disposed_message_throws()
    {
        var m = TestSupport.Adt();
        m.Dispose();
        Assert.Throws<ObjectDisposedException>(() => m.ToEr7String());
        using var live = TestSupport.Adt();
        Assert.Throws<ArgumentNullException>(() => live.WriteTo((TextWriter)null!));
    }

    [Theory]
    [MemberData(nameof(TestSupport.CorpusFiles), MemberType = typeof(TestSupport))]
    public void Corpus_round_trips_through_bytes(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestSupport.CorpusDirectory, file));
        using var m = Hl7V2Parser.Default.Parse(bytes.AsSpan()).Value!;
        Assert.Equal(bytes, m.ToBytes());
    }
}
