namespace Mender.Hl7.CodeGen.Importers;

/// <summary>Stable diagnostic codes for importing the terminology.hl7.org (THO) v2 tables.</summary>
public static class ThoDiagnosticCodes
{
    /// <summary>The folder has no <c>v2-tables.xml</c> table list.</summary>
    public const string MissingTableList = "HL7GEN-THO-0001";

    /// <summary>A file is not well-formed XML, or is not a FHIR CodeSystem.</summary>
    public const string InvalidFile = "HL7GEN-THO-0002";

    /// <summary>The table list names a code system for an HL7 table, but the folder has no file for it (warning: the table is imported with no values).</summary>
    public const string MissingCodeSystem = "HL7GEN-THO-0003";

    /// <summary>A code system file is for a table the table list does not have (warning: the file is skipped).</summary>
    public const string UnlistedCodeSystem = "HL7GEN-THO-0004";

    /// <summary>A code system has the same code twice (warning: the first is kept).</summary>
    public const string DuplicateCode = "HL7GEN-THO-0005";

    /// <summary>A table has a table type this importer does not know (warning: the table is skipped). Tables marked "no longer used" are skipped without one.</summary>
    public const string UnknownTableType = "HL7GEN-THO-0006";

    /// <summary>A table or value names an HL7 version Mender does not support (warning: the value is ignored).</summary>
    public const string UnknownVersion = "HL7GEN-THO-0007";
}
