namespace Mender.Hl7.V2.Internal;

/// <summary>Zero-copy navigation of raw ER7 text by separator.</summary>
internal static class RawNav
{
    /// <summary>Returns the 1-based <paramref name="index"/>th item of <paramref name="text"/> split by <paramref name="separator"/>.</summary>
    public static ReadOnlySpan<char> Item(ReadOnlySpan<char> text, char separator, int index, out bool exists)
    {
        var current = 1;
        var start = 0;
        while (true)
        {
            var rel = text[start..].IndexOf(separator);
            var end = rel < 0 ? text.Length : start + rel;
            if (current == index)
            {
                exists = true;
                return text[start..end];
            }

            if (rel < 0)
            {
                exists = false;
                return ReadOnlySpan<char>.Empty;
            }

            start = end + 1;
            current++;
        }
    }

    /// <summary>Number of items when split by <paramref name="separator"/>; an empty text has one empty item.</summary>
    public static int Count(ReadOnlySpan<char> text, char separator) => text.Count(separator) + 1;

    /// <summary>Splits into strings.</summary>
    public static List<string> Split(ReadOnlySpan<char> text, char separator)
    {
        var list = new List<string>(4);
        var start = 0;
        while (true)
        {
            var rel = text[start..].IndexOf(separator);
            if (rel < 0)
            {
                list.Add(new string(text[start..]));
                return list;
            }

            list.Add(new string(text.Slice(start, rel)));
            start += rel + 1;
        }
    }

    /// <summary>Selects a repetition, component and sub-component (1-based; 0 = whole level) from raw field text.</summary>
    public static ReadOnlySpan<char> Select(ReadOnlySpan<char> fieldRaw, EncodingCharacters d, int repetition, int component, int subComponent, out bool exists)
    {
        var rep = Item(fieldRaw, d.Repetition, repetition, out exists);
        if (!exists || component == 0)
        {
            return rep;
        }

        var comp = Item(rep, d.Component, component, out exists);
        if (!exists || subComponent == 0)
        {
            return comp;
        }

        return Item(comp, d.SubComponent, subComponent, out exists);
    }
}
