using Mender.Hl7.V2;

namespace Mender.Hl7.Testing;

/// <summary>Options for <see cref="Hl7Snapshot"/>.</summary>
public sealed class Hl7SnapshotOptions
{
    /// <summary>The default options: MSH-7 and MSH-10 are scrubbed.</summary>
    public static Hl7SnapshotOptions Default { get; } = new();

    /// <summary>
    /// Replace MSH-7 (date/time of message) and MSH-10 (control ID) with fixed placeholders,
    /// because generated messages such as ACKs give them new values on every run. Default true.
    /// </summary>
    public bool ScrubVolatileHeaderFields { get; init; } = true;
}

/// <summary>
/// Turns a message into stable snapshot text for golden-file tests: one segment per line,
/// ending with <c>\n</c> instead of <c>\r</c>, so snapshot files diff cleanly.
/// </summary>
public static class Hl7Snapshot
{
    /// <summary>Placeholder written in place of MSH-7.</summary>
    public const string ScrubbedDateTime = "{MSH-7}";

    /// <summary>Placeholder written in place of MSH-10.</summary>
    public const string ScrubbedControlId = "{MSH-10}";

    /// <summary>Returns the snapshot text of <paramref name="message"/>.</summary>
    public static string ToText(IReadOnlyHl7Message message, Hl7SnapshotOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ToText(message.ToEr7String(), options);
    }

    /// <summary>Returns the snapshot text of ER7 text. Accepts <c>\r</c>, <c>\n</c> or <c>\r\n</c> segment terminators.</summary>
    public static string ToText(string er7, Hl7SnapshotOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(er7);
        options ??= Hl7SnapshotOptions.Default;
        var segments = er7.Replace("\r\n", "\r", StringComparison.Ordinal).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length; i++)
        {
            if (options.ScrubVolatileHeaderFields && IsHeader(segments[i]))
            {
                segments[i] = ScrubHeader(segments[i]);
            }
        }

        return segments.Length == 0 ? string.Empty : string.Join('\n', segments) + "\n";
    }

    private static bool IsHeader(string segment) =>
        segment.Length > 3 && (segment.StartsWith("MSH", StringComparison.Ordinal) ||
                               segment.StartsWith("BHS", StringComparison.Ordinal) ||
                               segment.StartsWith("FHS", StringComparison.Ordinal));

    private static string ScrubHeader(string segment)
    {
        // Header fields are numbered from the separator itself: parts[0] is the segment ID,
        // parts[1] is MSH-2, so MSH-n is parts[n - 1].
        var separator = segment[3];
        var parts = segment.Split(separator);
        Replace(parts, 7, ScrubbedDateTime);
        Replace(parts, 10, ScrubbedControlId);
        return string.Join(separator, parts);
    }

    private static void Replace(string[] parts, int field, string placeholder)
    {
        var index = field - 1;
        if (index < parts.Length && parts[index].Length > 0)
        {
            parts[index] = placeholder;
        }
    }
}
