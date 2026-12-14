using System.Text;

namespace Mender.Hl7.V2.Internal;

/// <summary>
/// An editable component: its sub-components as raw (escaped) text.
/// <see cref="OriginalCount"/> remembers how many positions were received, so trailing empty
/// positions created by edits are trimmed on output while received ones are kept.
/// </summary>
internal sealed class ComponentNode
{
    // A component read from the original text keeps its raw text and splits it into
    // sub-components only when one is edited or read on its own.
    private string? _raw;
    private List<string>? _subs;

    public ComponentNode(List<string> subs, int originalCount)
    {
        _subs = subs;
        OriginalCount = originalCount;
    }

    private ComponentNode(string raw, int originalCount)
    {
        _raw = raw;
        OriginalCount = originalCount;
    }

    /// <summary>The sub-components as raw text. Splits the component on first use.</summary>
    public List<string> Subs
    {
        get
        {
            if (_subs is null)
            {
                _subs = _separator == '\0' ? [_raw!] : RawNav.Split(_raw!, _separator);
                _raw = null;
            }

            return _subs;
        }
    }

    private char _separator;

    public int OriginalCount { get; private set; }

    /// <summary>A component holding one plain value (no sub-components).</summary>
    public static ComponentNode Single(string raw) => new(raw, 0);

    public static ComponentNode NewEmpty() => Single(string.Empty);

    public static ComponentNode FromRaw(ReadOnlySpan<char> raw, EncodingCharacters d, bool original)
    {
        var count = original ? raw.Count(d.SubComponent) + 1 : 0;
        return new ComponentNode(raw.IsEmpty ? string.Empty : new string(raw), count) { _separator = d.SubComponent };
    }

    public ComponentNode Clone() =>
        _subs is null
            ? new ComponentNode(_raw!, OriginalCount) { _separator = _separator }
            : new ComponentNode(new List<string>(_subs), OriginalCount);

    public bool IsEmpty
    {
        get
        {
            if (_subs is null)
            {
                return _raw!.Length == 0;
            }

            foreach (var s in _subs)
            {
                if (s.Length != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public void ReplaceSubs(List<string> subs)
    {
        _subs = subs;
        _raw = null;
    }

    public void Write(StringBuilder sb, EncodingCharacters d)
    {
        if (_subs is null)
        {
            // Unsplit text is written as received; it holds the separator of the delimiters it was read with,
            // which are the message's own until the delimiters change (and then ConvertDelimiters splits it).
            sb.Append(_raw);
            return;
        }

        var n = _subs.Count;
        var keep = Math.Max(OriginalCount, 1);
        while (n > keep && _subs[n - 1].Length == 0)
        {
            n--;
        }

        for (var i = 0; i < n; i++)
        {
            if (i > 0)
            {
                sb.Append(d.SubComponent);
            }

            sb.Append(_subs[i]);
        }
    }

    public void ConvertDelimiters(EncodingCharacters from, EncodingCharacters to)
    {
        var subs = Subs;
        for (var i = 0; i < subs.Count; i++)
        {
            subs[i] = Hl7Escaping.ConvertDelimiters(subs[i], from, to);
        }
    }
}

/// <summary>An editable repetition: its components.</summary>
internal sealed class RepetitionNode
{
    public RepetitionNode(List<ComponentNode> comps, int originalCount)
    {
        Comps = comps;
        OriginalCount = originalCount;
    }

    public List<ComponentNode> Comps { get; private set; }

    public int OriginalCount { get; }

    public static RepetitionNode NewEmpty() => new([ComponentNode.NewEmpty()], 0);

    public static RepetitionNode FromRaw(ReadOnlySpan<char> raw, EncodingCharacters d, bool original)
    {
        var comps = new List<ComponentNode>(raw.Count(d.Component) + 1);
        foreach (var c in RawNav.Parts(raw, d.Component))
        {
            comps.Add(ComponentNode.FromRaw(c, d, original));
        }

        return new RepetitionNode(comps, original ? comps.Count : 0);
    }

    public RepetitionNode Clone()
    {
        var comps = new List<ComponentNode>(Comps.Count);
        foreach (var c in Comps)
        {
            comps.Add(c.Clone());
        }

        return new RepetitionNode(comps, OriginalCount);
    }

    public bool IsEmpty
    {
        get
        {
            foreach (var c in Comps)
            {
                if (!c.IsEmpty)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public void ReplaceComponents(List<ComponentNode> comps) => Comps = comps;

    public void Write(StringBuilder sb, EncodingCharacters d)
    {
        var n = Comps.Count;
        var keep = Math.Max(OriginalCount, 1);
        while (n > keep && Comps[n - 1].IsEmpty)
        {
            n--;
        }

        for (var i = 0; i < n; i++)
        {
            if (i > 0)
            {
                sb.Append(d.Component);
            }

            Comps[i].Write(sb, d);
        }
    }

    public string ToRaw(EncodingCharacters d)
    {
        var sb = new StringBuilder();
        Write(sb, d);
        return sb.ToString();
    }
}

/// <summary>
/// An editable field: its repetitions. Created on the first write to a field (the field overlay);
/// other fields in the segment keep pointing at the original text.
/// </summary>
internal sealed class FieldNode
{
    public FieldNode(List<RepetitionNode> reps, int originalCount)
    {
        Reps = reps;
        OriginalCount = originalCount;
    }

    public List<RepetitionNode> Reps { get; private set; }

    public int OriginalCount { get; }

    public static FieldNode NewEmpty() => new([RepetitionNode.NewEmpty()], 0);

    public static FieldNode FromRaw(ReadOnlySpan<char> raw, EncodingCharacters d, bool original)
    {
        var reps = new List<RepetitionNode>(raw.Count(d.Repetition) + 1);
        foreach (var r in RawNav.Parts(raw, d.Repetition))
        {
            reps.Add(RepetitionNode.FromRaw(r, d, original));
        }

        return new FieldNode(reps, original ? reps.Count : 0);
    }

    public FieldNode Clone()
    {
        var reps = new List<RepetitionNode>(Reps.Count);
        foreach (var r in Reps)
        {
            reps.Add(r.Clone());
        }

        return new FieldNode(reps, OriginalCount);
    }

    /// <summary>Repetitions in use: an entirely empty field counts as zero.</summary>
    public int EffectiveRepetitionCount => Reps.Count == 1 && Reps[0].IsEmpty ? 0 : Reps.Count;

    public void ReplaceRepetitions(List<RepetitionNode> reps) => Reps = reps;

    public void Write(StringBuilder sb, EncodingCharacters d)
    {
        var n = Reps.Count;
        var keep = Math.Max(OriginalCount, 1);
        while (n > keep && Reps[n - 1].IsEmpty)
        {
            n--;
        }

        for (var i = 0; i < n; i++)
        {
            if (i > 0)
            {
                sb.Append(d.Repetition);
            }

            Reps[i].Write(sb, d);
        }
    }

    public string ToRaw(EncodingCharacters d)
    {
        var sb = new StringBuilder();
        Write(sb, d);
        return sb.ToString();
    }

    public void ConvertDelimiters(EncodingCharacters from, EncodingCharacters to)
    {
        foreach (var r in Reps)
        {
            foreach (var c in r.Comps)
            {
                c.ConvertDelimiters(from, to);
            }
        }
    }
}
