using System.Buffers;
using System.Text;
using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2;

public sealed partial class Hl7Message
{
    /// <summary>
    /// Writes the message as ER7 text. Untouched segments, and untouched fields of edited segments,
    /// are copied from the original text byte for byte.
    /// </summary>
    public string ToEr7String(Er7WriteOptions? options = null)
    {
        ThrowIfDisposed();
        var sb = new StringBuilder(_text.Length + 64);
        WriteCore(sb, options ?? Er7WriteOptions.Default);
        return sb.ToString();
    }

    /// <summary>Writes the message as ER7 text to a buffer writer.</summary>
    public void WriteTo(IBufferWriter<char> writer, Er7WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var text = ToEr7String(options);
        writer.Write(text.AsSpan());
    }

    /// <summary>Writes the message as ER7 text to a text writer.</summary>
    public void WriteTo(TextWriter writer, Er7WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(ToEr7String(options));
    }

    /// <summary>
    /// Encodes the message as bytes. Without an explicit <paramref name="encoding"/>, the character set
    /// in MSH-18 is used when known, otherwise <see cref="Hl7ParseOptions.DefaultEncoding"/>.
    /// </summary>
    public byte[] ToBytes(Encoding? encoding = null)
    {
        encoding ??= Hl7CharacterSets.ResolveForMessage(this) ?? _parseOptions.DefaultEncoding;
        return encoding.GetBytes(ToEr7String());
    }

    /// <summary>Writes one segment as ER7 text (no terminator). The text may contain PHI.</summary>
    public string GetSegmentText(Hl7SegmentHandle segment)
    {
        var node = Resolve(segment);
        var sb = new StringBuilder();
        WriteSegment(sb, node);
        return sb.ToString();
    }

    private void WriteCore(StringBuilder sb, Er7WriteOptions options)
    {
        var terminateLast = options.TerminateLastSegment ?? (_originalTerminatesLast || _structureChanged);
        for (var i = 0; i < _segments.Count; i++)
        {
            WriteSegment(sb, _segments[i]);
            if (i < _segments.Count - 1 || terminateLast)
            {
                sb.Append(options.SegmentTerminator);
            }
        }
    }

    private void WriteSegment(StringBuilder sb, SegmentNode node)
    {
        if (!node.IsModified)
        {
            sb.Append(_text.Slice(node.Start, node.Length));
            return;
        }

        var d = Delimiters;
        sb.Append(node.SegmentId);
        var first = 1;
        if (node.IsMsh)
        {
            sb.Append(d.Field).Append(d.Msh2);
            first = 3;
        }

        var last = LastFieldToWrite(node);
        for (var f = first; f <= last; f++)
        {
            sb.Append(d.Field);
            WriteField(sb, node, f);
        }
    }

    private void WriteField(StringBuilder sb, SegmentNode node, int field)
    {
        if (node.Overlay is not null && node.Overlay.TryGetValue(field, out var fieldNode))
        {
            fieldNode.Write(sb, Delimiters);
            return;
        }

        var raw = OriginalFieldRaw(node, field, out var exists);
        if (exists)
        {
            sb.Append(raw);
        }
    }

    private int LastFieldToWrite(SegmentNode node)
    {
        var last = OriginalFieldCount(node);
        if (node.Overlay is null)
        {
            return last;
        }

        var probe = new StringBuilder();
        foreach (var (field, fieldNode) in node.Overlay)
        {
            if (field <= last)
            {
                continue;
            }

            probe.Clear();
            fieldNode.Write(probe, Delimiters);
            if (probe.Length > 0)
            {
                last = field;
            }
        }

        return last;
    }
}
