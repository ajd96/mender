using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2.Tests;

/// <summary>The small data structures added by the performance pass (WP-8.1).</summary>
public sealed class PerformanceInternalsTests
{
    [Fact]
    public void Field_overlay_keeps_fields_sorted_and_grows()
    {
        var overlay = new FieldOverlay();
        int[] order = [9, 2, 30, 5, 1, 17];
        foreach (var f in order)
        {
            overlay[f] = FieldNode.NewEmpty();
        }

        var replacement = FieldNode.NewEmpty();
        overlay[5] = replacement;

        var keys = new List<int>();
        foreach (var (field, _) in overlay)
        {
            keys.Add(field);
        }

        Assert.Equal([1, 2, 5, 9, 17, 30], keys);
        Assert.Equal(6, overlay.Count);
        Assert.True(overlay.TryGetValue(5, out var found));
        Assert.Same(replacement, found);
        Assert.True(overlay.ContainsKey(30));
        Assert.False(overlay.ContainsKey(3));
        Assert.False(overlay.TryGetValue(3, out _));
    }

    [Fact]
    public void Short_string_cache_shares_short_tokens_only()
    {
        var a = ShortStringCache.Get("PID".AsSpan());
        var b = ShortStringCache.Get("PIDX".AsSpan(0, 3));
        Assert.Equal("PID", a);
        Assert.Same(a, b);

        Assert.Same(string.Empty, ShortStringCache.Get([]));

        var longText = "ABCDEFGHIJ";
        var long1 = ShortStringCache.Get(longText.AsSpan());
        var long2 = ShortStringCache.Get(longText.AsSpan());
        Assert.Equal(longText, long1);
        Assert.NotSame(long1, long2);
    }

    [Fact]
    public void Short_string_cache_is_correct_under_slot_collisions()
    {
        for (var i = 0; i < 5000; i++)
        {
            var text = i.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(text, ShortStringCache.Get(text.AsSpan()));
        }
    }

    [Theory]
    [InlineData("", new[] { "" })]
    [InlineData("A", new[] { "A" })]
    [InlineData("A^B", new[] { "A", "B" })]
    [InlineData("^", new[] { "", "" })]
    [InlineData("A^^C^", new[] { "A", "", "C", "" })]
    public void Parts_and_split_agree(string text, string[] expected)
    {
        var parts = new List<string>();
        foreach (var part in RawNav.Parts(text, '^'))
        {
            parts.Add(new string(part));
        }

        Assert.Equal(expected, parts);
        Assert.Equal(expected, RawNav.Split(text, '^'));
    }

    [Fact]
    public void Segment_ids_from_a_reserved_block_are_unique_across_parses()
    {
        using var first = Hl7V2Parser.Default.Parse(Testing.SyntheticMessages.AdtA01V251).Value!;
        using var second = Hl7V2Parser.Default.Parse(Testing.SyntheticMessages.AdtA01V251).Value!;
        var ids = first.Segments.Concat(second.Segments).Select(s => s.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Repeated_edits_to_one_field_build_on_each_other()
    {
        using var message = Hl7V2Parser.Default.Parse(Testing.SyntheticMessages.AdtA01V251).Value!;
        message.Set("PID-5.1", "ONE").EnsureSucceeded();
        message.Set("PID-5.2", "TWO|PIPE").EnsureSucceeded();
        message.Set("PID-5.4.2", "SUB").EnsureSucceeded();
        message.Set("PID-5.1", "THREE").EnsureSucceeded();

        Assert.Equal("THREE", message.Get("PID-5.1").Text);
        Assert.Equal("TWO|PIPE", message.Get("PID-5.2").Text);
        Assert.Equal("SUB", message.Get("PID-5.4.2").Text);
        Assert.Equal(4, message.Changes.Count);
        Testing.Hl7Assert.UntouchedSegmentsIdentical(Testing.SyntheticMessages.AdtA01V251, message.ToEr7String(), "PID");
    }

    [Fact]
    public void A_rejected_re_edit_leaves_the_field_unchanged()
    {
        var options = new Hl7ParseOptions { EditPolicy = EditPolicy.Strict };
        using var message = Hl7V2Parser.Default.Parse(Testing.SyntheticMessages.AdtA01V251, options).Value!;
        message.Set("PID-5.1", "ONE").EnsureSucceeded();
        var before = message.ToEr7String();

        var result = message.Set("PID-5[3].1", "NOPE");

        Assert.False(result.Succeeded);
        Assert.Equal("HL7V2-EDIT-0004", result.Diagnostic!.Code);
        Assert.Equal(before, message.ToEr7String());
    }

    [Fact]
    public void Components_read_whole_keep_their_sub_components()
    {
        using var message = Hl7V2Parser.Default.Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|1|P|2.5.1\rPID|1||X&Y&&Z^^^H||N").Value!;
        message.Set("PID-3.4", "H2").EnsureSucceeded();
        Assert.Equal("X&Y&&Z", message.Get("PID-3.1").Raw);
        Assert.Equal("Z", message.Get("PID-3.1.4").Text);
        Assert.Contains("PID|1||X&Y&&Z^^^H2||N", message.ToEr7String(), StringComparison.Ordinal);
    }
}
