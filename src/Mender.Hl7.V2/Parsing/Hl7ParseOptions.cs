using System.Text;

namespace Mender.Hl7.V2;

/// <summary>How strictly input is checked (ADR-006: lenient in, strict out).</summary>
public enum ParseMode
{
    /// <summary>
    /// The default. Non-conformant input is accepted with warnings: <c>\n</c> and <c>\r\n</c> terminators,
    /// leading whitespace or junk before MSH, unknown segments.
    /// </summary>
    Lenient = 0,

    /// <summary>Structural problems are errors and the parse fails.</summary>
    Strict = 1,

    /// <summary>
    /// Like <see cref="Lenient"/>, but the input is first normalised: line endings become <c>\r</c>,
    /// and trailing whitespace and trailing field separators are removed from each segment.
    /// The original bytes are not kept, so round-trips are not byte-identical.
    /// </summary>
    Repair = 2,
}

/// <summary>Resource limits that protect against oversized or hostile input.</summary>
public sealed class ParserLimits
{
    /// <summary>Largest message accepted, in characters. Default 16 Mi.</summary>
    public int MaxMessageLength { get; set; } = 16 * 1024 * 1024;

    /// <summary>Most segments in one message. Default 10,000.</summary>
    public int MaxSegments { get; set; } = 10_000;

    /// <summary>Most fields in one segment. Default 1,000.</summary>
    public int MaxFieldsPerSegment { get; set; } = 1_000;

    /// <summary>Most repetitions in one field after an edit. Default 1,000.</summary>
    public int MaxRepetitionsPerField { get; set; } = 1_000;

    /// <summary>
    /// Highest component position, and highest subcomponent position, that an edit may write. Default 100.
    /// Edits also may not write past <see cref="MaxFieldsPerSegment"/>.
    /// </summary>
    public int MaxComponents { get; set; } = 100;
}

/// <summary>Options for <see cref="Hl7V2Parser"/>.</summary>
public sealed class Hl7ParseOptions
{
    /// <summary>Default options.</summary>
    public static Hl7ParseOptions Default { get; } = new();

    /// <summary>Strictness. Default <see cref="ParseMode.Lenient"/>.</summary>
    public ParseMode Mode { get; set; } = ParseMode.Lenient;

    /// <summary>Resource limits.</summary>
    public ParserLimits Limits { get; set; } = new();

    /// <summary>
    /// Encoding for byte input when MSH-18 is empty or unknown, and for <see cref="Hl7Message.ToBytes"/>.
    /// Default UTF-8. HL7's nominal default is ASCII, which UTF-8 covers.
    /// </summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Version assumed when MSH-12 is empty. Default <see cref="Hl7Version.Unknown"/>.</summary>
    public Hl7Version DefaultVersion { get; set; } = Hl7Version.Unknown;

    /// <summary>Edit policy given to parsed messages.</summary>
    public EditPolicy EditPolicy { get; set; } = EditPolicy.Lenient;

    /// <summary>Change log options given to parsed messages.</summary>
    public ChangeLogOptions ChangeLogOptions { get; set; } = ChangeLogOptions.Default;
}
