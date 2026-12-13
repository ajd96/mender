namespace Mender.Hl7.CodeGen.Ir;

/// <summary>Stable diagnostic codes for reading and validating the Spec IR.</summary>
public static class IrDiagnosticCodes
{
    /// <summary>The file is not valid IR JSON: bad syntax, a wrong type or a property the format does not have.</summary>
    public const string InvalidJson = "HL7GEN-IR-0001";

    /// <summary>The file's <c>schemaVersion</c> is not one this tool reads.</summary>
    public const string UnsupportedSchemaVersion = "HL7GEN-IR-0002";

    /// <summary>The HL7 version is not one Mender supports (2.1 to 2.9.1).</summary>
    public const string UnsupportedVersion = "HL7GEN-IR-0003";

    /// <summary>Two items share an id, code, number or position.</summary>
    public const string Duplicate = "HL7GEN-IR-0004";

    /// <summary>A required value is missing or empty.</summary>
    public const string MissingValue = "HL7GEN-IR-0005";

    /// <summary>An id, code or table number does not have the expected form.</summary>
    public const string InvalidIdentifier = "HL7GEN-IR-0006";

    /// <summary>Field sequences or component positions do not run 1, 2, 3 and so on.</summary>
    public const string InvalidSequence = "HL7GEN-IR-0007";

    /// <summary>A field or component names a data type the version does not define.</summary>
    public const string UnknownDataType = "HL7GEN-IR-0008";

    /// <summary>A message structure names a segment the version does not define.</summary>
    public const string UnknownSegment = "HL7GEN-IR-0009";

    /// <summary>An event names a message structure the version does not define.</summary>
    public const string UnknownStructure = "HL7GEN-IR-0010";

    /// <summary>A field or component names a table the version does not define (warning: tables may come from another source).</summary>
    public const string UnknownTable = "HL7GEN-IR-0011";

    /// <summary>An item cites a source the version does not list.</summary>
    public const string UnknownSource = "HL7GEN-IR-0012";

    /// <summary><c>maxRepetitions</c> is not 1 or more, or -1 for unbounded.</summary>
    public const string InvalidRepetitions = "HL7GEN-IR-0013";

    /// <summary>A length is not positive, or a conformance length is not a number followed by an optional <c>=</c> or <c>#</c>.</summary>
    public const string InvalidLength = "HL7GEN-IR-0014";

    /// <summary>A primitive type has components, or a composite type has none.</summary>
    public const string InvalidDataTypeShape = "HL7GEN-IR-0015";

    /// <summary>A structure element is malformed: a group without children, or a segment with children.</summary>
    public const string InvalidStructureElement = "HL7GEN-IR-0016";

    /// <summary>A composite type contains itself, directly or through other types (warning).</summary>
    public const string RecursiveDataType = "HL7GEN-IR-0017";

    /// <summary>The version lists no sources.</summary>
    public const string NoSources = "HL7GEN-IR-0018";

    /// <summary>The file name does not match the version it holds.</summary>
    public const string FileNameMismatch = "HL7GEN-IR-0019";
}
