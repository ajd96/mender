namespace Mender.Hl7.CodeGen.Importers;

/// <summary>Stable diagnostic codes for importing the v2+ StructureDefinitions.</summary>
public static class V2PlusDiagnosticCodes
{
    /// <summary>The folder has no <c>segment/segments</c> folder, so it is not a v2+ source folder.</summary>
    public const string NotASourceFolder = "HL7GEN-V2P-0001";

    /// <summary>A file is not valid JSON, is not a StructureDefinition, or has an id of the wrong form (warning: the file is skipped).</summary>
    public const string InvalidFile = "HL7GEN-V2P-0002";

    /// <summary>An element's path is not <c>ID.n</c> or <c>ID.n-name</c> (warning: the element is skipped).</summary>
    public const string InvalidElement = "HL7GEN-V2P-0003";

    /// <summary>An element has an optionality code the IR does not have (warning: imported as O).</summary>
    public const string UnknownUsage = "HL7GEN-V2P-0004";

    /// <summary>A field has no valid <c>max</c> cardinality (warning: imported as 1).</summary>
    public const string InvalidCardinality = "HL7GEN-V2P-0005";

    /// <summary>An element that is not withdrawn has no data type (warning: imported without one).</summary>
    public const string MissingDataType = "HL7GEN-V2P-0006";
}
