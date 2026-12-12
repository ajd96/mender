using System.Text;

namespace Mender.Hl7.V2;

/// <summary>
/// Builds a new v2 message with the same editing API as parsed messages.
/// </summary>
/// <example>
/// <code>
/// using var msg = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A08^ADT_A01")
///     .Set("MSH-3", "EPR")
///     .Set("PID-3[1].1", "123456")
///     .Build();
/// </code>
/// </example>
public sealed class Hl7MessageBuilder
{
    private Hl7Message? _message;

    private Hl7MessageBuilder(Hl7Message message) => _message = message;

    /// <summary>
    /// Starts a message with an MSH segment holding the delimiters, MSH-7 (timestamp), MSH-9 (message type,
    /// written with <c>^</c> between components), MSH-10 (control ID), MSH-11 (<c>P</c>) and MSH-12 (version).
    /// </summary>
    /// <param name="version">MSH-12.</param>
    /// <param name="messageType">MSH-9 with <c>^</c> between components, e.g. <c>ADT^A01^ADT_A01</c>.</param>
    /// <param name="controlId">MSH-10. A new 20-character ID when omitted.</param>
    /// <param name="delimiters">Delimiters. <see cref="EncodingCharacters.Default"/> when omitted.</param>
    /// <param name="timestamp">MSH-7. The current time when omitted.</param>
    /// <param name="processingId">MSH-11. Default <c>P</c> (production).</param>
    /// <param name="options">Parse options for the new message (edit policy, limits, encoding).</param>
    public static Hl7MessageBuilder Create(
        Hl7Version version,
        string messageType,
        string? controlId = null,
        EncodingCharacters? delimiters = null,
        DateTimeOffset? timestamp = null,
        string processingId = "P",
        Hl7ParseOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        var d = delimiters ?? EncodingCharacters.Default;
        if (!d.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(delimiters));
        }

        var type = new StringBuilder();
        var parts = messageType.Split('^');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                type.Append(d.Component);
            }

            type.Append(Hl7Escaping.Escape(parts[i], d));
        }

        var ts = Hl7DateTime.FromDateTimeOffset(timestamp ?? DateTimeOffset.Now).ToString();
        var id = Hl7Escaping.Escape(controlId ?? NewControlId(), d);
        var f = d.Field;
        var msh = new StringBuilder()
            .Append("MSH").Append(f).Append(d.Msh2)
            .Append(f) // MSH-3
            .Append(f) // MSH-4
            .Append(f) // MSH-5
            .Append(f) // MSH-6
            .Append(f).Append(ts) // MSH-7
            .Append(f) // MSH-8
            .Append(f).Append(type) // MSH-9
            .Append(f).Append(id) // MSH-10
            .Append(f).Append(Hl7Escaping.Escape(processingId, d)) // MSH-11
            .Append(f).Append(Hl7Escaping.Escape(version.Value, d)) // MSH-12
            .Append('\r')
            .ToString();

        var result = Hl7V2Parser.ParseInternal(msh.AsSpan(), options ?? Hl7ParseOptions.Default);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException("The MSH segment could not be built: " + string.Join("; ", result.Diagnostics));
        }

        return new Hl7MessageBuilder(result.Value);
    }

    /// <summary>Creates a 20-character message control ID.</summary>
    public static string NewControlId() => Guid.NewGuid().ToString("N")[..20].ToUpperInvariant();

    /// <summary>
    /// Writes a value (escaped). If the path's segment does not exist yet it is appended first.
    /// Throws when the edit is rejected.
    /// </summary>
    public Hl7MessageBuilder Set(string path, string value)
    {
        var p = EnsureSegment(path);
        Current.Set(p, value).EnsureSucceeded();
        return this;
    }

    /// <summary>
    /// Writes an ER7 value as given, e.g. a composite <c>A^B</c>. If the path's segment does not exist yet
    /// it is appended first. Throws when the edit is rejected.
    /// </summary>
    public Hl7MessageBuilder SetRaw(string path, string raw)
    {
        var p = EnsureSegment(path);
        Current.Set(p, raw, EscapeMode.Raw).EnsureSucceeded();
        return this;
    }

    /// <summary>Writes HL7 null, appending the segment first if needed. Throws when the edit is rejected.</summary>
    public Hl7MessageBuilder SetNull(string path)
    {
        var p = EnsureSegment(path);
        Current.SetNull(p).EnsureSucceeded();
        return this;
    }

    private Hl7Path EnsureSegment(string path)
    {
        var p = Hl7Path.Parse(path);
        var message = Current;
        if (p.Groups.Count == 0
            && p.SegmentOccurrence is Hl7Path.Unspecified or 1
            && !message.TryGetSegment(p.SegmentId, 1, out _))
        {
            message.AddSegment(p.SegmentId);
        }

        return p;
    }

    /// <summary>Appends a segment and lets <paramref name="configure"/> fill it.</summary>
    public Hl7MessageBuilder AddSegment(string segmentId, Action<Hl7SegmentEditor>? configure = null)
    {
        var editor = Current.AddSegment(segmentId);
        configure?.Invoke(editor);
        return this;
    }

    /// <summary>
    /// Returns the message. The builder cannot be used afterwards. The change log is cleared,
    /// so the new message starts with no recorded edits.
    /// </summary>
    public Hl7Message Build()
    {
        var message = Current;
        _message = null;
        return message.CommitAsBuilt();
    }

    private Hl7Message Current => _message ?? throw new InvalidOperationException("Build() has already been called.");
}
