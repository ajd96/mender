namespace Mender.Hl7.V2.Tests;

public class EscapingTests
{
    private static readonly EncodingCharacters D = EncodingCharacters.Default;

    [Fact]
    public void Escape_replaces_each_delimiter()
    {
        Assert.Equal(@"a\F\b\S\c\R\d\E\e\T\f", Hl7Escaping.Escape("a|b^c~d\\e&f", D));
    }

    [Theory]
    [InlineData(@"a\F\b\S\c", "a|b^c")]           // old delimiters are plain text under the new set
    [InlineData(@"a\F\b@c", @"a|b$S$c")]            // literal clash with a new delimiter is escaped
    [InlineData(@"\E\", @"\")]                      // old escape character becomes literal text
    [InlineData(@"line\.br\next", @"line$.br$next")] // formatting escapes keep their content
    [InlineData(@"\X0D\", @"$X0D$")]                 // hex escapes keep their content
    public void ConvertDelimiters_keeps_the_text_and_re_escapes(string raw, string expected)
    {
        var to = new EncodingCharacters('!', '@', '#', '$', '%');
        var converted = Hl7Escaping.ConvertDelimiters(raw, D, to);
        Assert.Equal(expected, converted);
        Assert.Equal(Hl7Escaping.Unescape(raw, D), Hl7Escaping.Unescape(converted, to));
    }

    [Fact]
    public void Escape_turns_line_breaks_into_hex_so_values_never_end_a_segment()
    {
        Assert.Equal(@"a\X0D\b\X0A\c", Hl7Escaping.Escape("a\rb\nc", D));
    }

    [Fact]
    public void Escape_returns_plain_text_unchanged()
    {
        Assert.Equal("Plain text 123", Hl7Escaping.Escape("Plain text 123", D));
    }

    [Fact]
    public void Truncation_character_is_escaped_in_v27_and_later()
    {
        var d = EncodingCharacters.DefaultWithTruncation;
        var escaped = Hl7Escaping.Escape("50# off", d);
        Assert.Equal(@"50\P\ off", escaped);
        Assert.Equal("50# off", Hl7Escaping.Unescape(escaped, d));
    }

    [Theory]
    [InlineData("")]
    [InlineData("simple")]
    [InlineData("|^~\\&")]
    [InlineData("\\\\double")]
    [InlineData("line1\rline2\nline3")]
    [InlineData("Ünïcödé text — dash")]
    public void Unescape_reverses_Escape(string value)
    {
        Assert.Equal(value, Hl7Escaping.Unescape(Hl7Escaping.Escape(value, D), D));
    }

    [Fact]
    public void Unescape_reverses_Escape_for_random_text()
    {
        var random = new Random(20241211);
        const string alphabet = "abcXYZ019 |^~\\&#\r\n.é€";
        for (var i = 0; i < 2_000; i++)
        {
            var chars = new char[random.Next(0, 40)];
            for (var j = 0; j < chars.Length; j++)
            {
                chars[j] = alphabet[random.Next(alphabet.Length)];
            }

            var value = new string(chars);
            Assert.Equal(value, Hl7Escaping.Unescape(Hl7Escaping.Escape(value, D), D));
        }
    }

    [Fact]
    public void Unescape_decodes_hex()
    {
        Assert.Equal("Hello", Hl7Escaping.Unescape(@"\X48656C6C6F\", D));
    }

    [Fact]
    public void Unescape_turns_line_break_commands_into_newlines_and_drops_highlighting()
    {
        Assert.Equal("Line one\nbold line", Hl7Escaping.Unescape(@"Line one\.br\\H\bold\N\ line", D));
        Assert.Equal("a\n\nb", Hl7Escaping.Unescape(@"a\.sp 2\b", D));
    }

    [Fact]
    public void Unescape_keeps_local_and_unterminated_escapes()
    {
        Assert.Equal(@"x\Zlocal\y", Hl7Escaping.Unescape(@"x\Zlocal\y", D));
        Assert.Equal(@"broken \F", Hl7Escaping.Unescape(@"broken \F", D));
    }

    [Fact]
    public void Unescape_caps_formatting_expansion()
    {
        var text = Hl7Escaping.Unescape(@"\.sp 1000000\", D);
        Assert.Equal(Hl7Escaping.MaxFormattingExpansion, text.Length);
    }

    [Fact]
    public void ToHtml_renders_formatting_and_encodes_text()
    {
        Assert.Equal("a&lt;b <strong>bold</strong><br/>next", Hl7Escaping.ToHtml(@"a<b \H\bold\N\\.br\next", D));
    }

    [Fact]
    public void ContainsStructuralDelimiters_ignores_escape_character()
    {
        Assert.False(Hl7Escaping.ContainsStructuralDelimiters(@"a\E\b", D));
        Assert.True(Hl7Escaping.ContainsStructuralDelimiters("a^b", D));
    }

    [Theory]
    [InlineData(@"<\F\>", "<|>")]
    [InlineData(@"<\S\>", "<^>")]
    [InlineData(@"<\T\>", "<&>")]
    [InlineData(@"<\R\>", "<~>")]
    [InlineData(@"<\E\>", @"<\>")]
    [InlineData(@"<\X41\>", "<A>")]
    [InlineData(@"<\X4142\>", "<AB>")]
    [InlineData(@"<\H\>", "<>")]
    [InlineData(@"<\N\>", "<>")]
    [InlineData(@"<\.br\>", "<\n>")]
    [InlineData(@"<\.sp\>", "<\n>")]
    [InlineData(@"<\.sp 3\>", "<\n\n\n>")]
    [InlineData(@"<\.sp +2\>", "<\n\n>")]
    [InlineData(@"<\.sk 2\>", "<  >")]
    [InlineData(@"<\.sk\>", "<>")]
    [InlineData(@"<\.in 4\>", "<>")]
    [InlineData(@"<\.ti -2\>", "<>")]
    [InlineData(@"<\.fi\>", "<>")]
    [InlineData(@"<\.nf\>", "<>")]
    [InlineData(@"<\.ce\>", "<>")]
    [InlineData(@"<\C2842\>", "<>")]
    [InlineData(@"<\M2442\>", "<>")]
    [InlineData(@"<\Zlocal\>", @"<\Zlocal\>")]
    [InlineData(@"<\XZZ\>", @"<\XZZ\>")]
    public void Each_escape_sequence_unescapes_as_specified(string raw, string expected)
    {
        Assert.Equal(expected, Hl7Escaping.Unescape(raw, D));
    }

    [Fact]
    public void Each_delimiter_escapes_to_its_own_sequence()
    {
        Assert.Equal(@"\F\", Hl7Escaping.Escape("|", D));
        Assert.Equal(@"\S\", Hl7Escaping.Escape("^", D));
        Assert.Equal(@"\T\", Hl7Escaping.Escape("&", D));
        Assert.Equal(@"\R\", Hl7Escaping.Escape("~", D));
        Assert.Equal(@"\E\", Hl7Escaping.Escape(@"\", D));
    }
}
