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
}
