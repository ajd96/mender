namespace Mender.Hl7.V2;

/// <summary>Stable diagnostic codes raised by the v2 core.</summary>
public static class Hl7V2DiagnosticCodes
{
#pragma warning disable CS1591
    // Parsing
    public const string EmptyInput = "HL7V2-PARSE-0001";
    public const string MissingMsh = "HL7V2-PARSE-0002";
    public const string InvalidDelimiters = "HL7V2-PARSE-0003";
    public const string InvalidSegmentId = "HL7V2-PARSE-0004";
    public const string NonStandardTerminator = "HL7V2-PARSE-0005";
    public const string MessageTooLarge = "HL7V2-PARSE-0006";
    public const string TooManySegments = "HL7V2-PARSE-0007";
    public const string TooManyFields = "HL7V2-PARSE-0008";
    public const string MissingVersion = "HL7V2-PARSE-0009";
    public const string UnknownCharacterSet = "HL7V2-PARSE-0010";
    public const string LeadingContentSkipped = "HL7V2-PARSE-0011";
    public const string BatchSegmentIgnored = "HL7V2-PARSE-0012";
    public const string MissingFieldSeparator = "HL7V2-PARSE-0013";
    public const string UnsupportedVersion = "HL7V2-PARSE-0014";

    // Paths
    public const string InvalidPath = "HL7V2-PATH-0001";
    public const string GroupPathUnsupported = "HL7V2-PATH-0002";

    // Editing
    public const string SegmentNotFound = "HL7V2-EDIT-0001";
    public const string DelimiterFieldNotSettable = "HL7V2-EDIT-0002";
    public const string LiteralNullInSet = "HL7V2-EDIT-0003";
    public const string AutoExpansionDisabled = "HL7V2-EDIT-0004";
    public const string RawValueInvalidAtLevel = "HL7V2-EDIT-0005";
    public const string WildcardNotAllowed = "HL7V2-EDIT-0006";
    public const string MshNotMovable = "HL7V2-EDIT-0007";
    public const string InvalidSegmentIdForEdit = "HL7V2-EDIT-0008";
    public const string TooManyRepetitions = "HL7V2-EDIT-0009";
    public const string InvalidEncodingCharacters = "HL7V2-EDIT-0010";
    public const string RepetitionOutOfRange = "HL7V2-EDIT-0011";
    public const string InvalidTargetLevel = "HL7V2-EDIT-0012";
    public const string PositionOutOfRange = "HL7V2-EDIT-0013";
#pragma warning restore CS1591
}
