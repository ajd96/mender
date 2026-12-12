using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Mender.Hl7.V2.Transform.Internal;

/// <summary>
/// A binding made by a loop or a <c>[*]</c> step: inside it, unindexed paths to the same segment
/// (and, for a repetition loop, the same field) refer to the current occurrence.
/// </summary>
internal sealed record Scope(Scope? Parent, Hl7SegmentHandle Segment, int Field, int Repetition);

/// <summary>A reference to segments, e.g. <c>ZPI</c>, <c>OBX[2]</c> or <c>OBX[*]</c>.</summary>
internal readonly record struct SegmentRef(string SegmentId, int Occurrence)
{
    public static bool TryParse(string text, out SegmentRef result)
    {
        result = default;
        var open = text.IndexOf('[', StringComparison.Ordinal);
        var id = open < 0 ? text : text[..open];
        if (!Hl7Path.IsSegmentId(id))
        {
            return false;
        }

        var occurrence = Hl7Path.Unspecified;
        if (open >= 0)
        {
            if (!text.EndsWith(']'))
            {
                return false;
            }

            var inner = text.AsSpan(open + 1, text.Length - open - 2);
            if (inner is "*")
            {
                occurrence = Hl7Path.All;
            }
            else if (!int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out occurrence) || occurrence < 1)
            {
                return false;
            }
        }

        result = new SegmentRef(id, occurrence);
        return true;
    }

    public override string ToString() => Occurrence switch
    {
        Hl7Path.All => SegmentId + "[*]",
        Hl7Path.Unspecified => SegmentId,
        _ => SegmentId + "[" + Occurrence.ToString(CultureInfo.InvariantCulture) + "]",
    };
}

/// <summary>One concrete position a path resolves to.</summary>
internal readonly record struct Target(Hl7SegmentHandle Segment, int Field, int Repetition, int Component, int SubComponent)
{
    /// <summary>The path relative to the segment, as the handle-based edit API takes it, e.g. <c>3[2].1</c>.</summary>
    public string Relative
    {
        get
        {
            var text = Field.ToString(CultureInfo.InvariantCulture);
            if (Repetition == Hl7Path.Append)
            {
                text += "[+]";
            }
            else if (Repetition > 0)
            {
                text += "[" + Repetition.ToString(CultureInfo.InvariantCulture) + "]";
            }

            if (Component > 0)
            {
                text += "." + Component.ToString(CultureInfo.InvariantCulture);
                if (SubComponent > 0)
                {
                    text += "." + SubComponent.ToString(CultureInfo.InvariantCulture);
                }
            }

            return text;
        }
    }
}

internal static class PathResolver
{
    private const int MaxRepetitionProbe = 4096;

    /// <summary>Parses a path used in a transform: no group paths and no <c>[+]</c>.</summary>
    public static bool TryParseValuePath(string text, [NotNullWhen(true)] out Hl7Path? path, out string? error)
    {
        if (!Hl7Path.TryParse(text, out path, out error))
        {
            return false;
        }

        if (path.Groups.Count > 0)
        {
            error = "Group paths need the optional typed models; transforms use segment paths.";
            path = null;
            return false;
        }

        if (path.Repetition == Hl7Path.Append)
        {
            error = "'[+]' is only allowed in the path of a set step.";
            path = null;
            return false;
        }

        return true;
    }

    /// <summary>Segments a reference selects, honouring loop bindings for unindexed references.</summary>
    public static List<Hl7SegmentHandle> SelectSegments(Hl7Message message, string segmentId, int occurrence, Scope? scope, bool unindexedMeansAll)
    {
        var result = new List<Hl7SegmentHandle>();
        if (occurrence == Hl7Path.All)
        {
            result.AddRange(message.FindSegments(segmentId));
            return result;
        }

        if (occurrence == Hl7Path.Unspecified)
        {
            for (var s = scope; s is not null; s = s.Parent)
            {
                if (s.Segment.SegmentId == segmentId)
                {
                    if (message.Contains(s.Segment))
                    {
                        result.Add(s.Segment);
                    }

                    return result;
                }
            }

            if (unindexedMeansAll)
            {
                result.AddRange(message.FindSegments(segmentId));
                return result;
            }
        }

        if (message.TryGetSegment(segmentId, occurrence == Hl7Path.Unspecified ? 1 : occurrence, out var handle))
        {
            result.Add(handle);
        }

        return result;
    }

    /// <summary>Every position a path addresses, in message order.</summary>
    public static List<Target> Targets(Hl7Message message, Hl7Path path, Scope? scope)
    {
        var targets = new List<Target>();
        foreach (var segment in SelectSegments(message, path.SegmentId, path.SegmentOccurrence, scope, unindexedMeansAll: false))
        {
            if (path.Repetition == Hl7Path.All)
            {
                var count = RepetitionCount(message, segment, path.Field);
                for (var r = 1; r <= count; r++)
                {
                    targets.Add(new Target(segment, path.Field, r, path.Component, path.SubComponent));
                }

                continue;
            }

            var repetition = path.Repetition;
            if (repetition == Hl7Path.Unspecified)
            {
                for (var s = scope; s is not null; s = s.Parent)
                {
                    if (s.Segment == segment && s.Field == path.Field && s.Repetition > 0)
                    {
                        repetition = s.Repetition;
                        break;
                    }
                }
            }

            targets.Add(new Target(segment, path.Field, repetition, path.Component, path.SubComponent));
        }

        return targets;
    }

    /// <summary>The values a path addresses. Positions that do not exist are skipped.</summary>
    public static IEnumerable<Hl7Value> Read(Hl7Message message, Hl7Path path, Scope? scope)
    {
        foreach (var target in Targets(message, path, scope))
        {
            var value = message.Get(target.Segment, target.Relative);
            if (value.Exists)
            {
                yield return value;
            }
        }
    }

    public static int RepetitionCount(Hl7Message message, Hl7SegmentHandle segment, int field)
    {
        var count = 0;
        while (count < MaxRepetitionProbe &&
               message.Get(segment, field.ToString(CultureInfo.InvariantCulture) + "[" + (count + 1).ToString(CultureInfo.InvariantCulture) + "]").Exists)
        {
            count++;
        }

        return count;
    }
}
