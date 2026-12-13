namespace Mender.Hl7.V2.Anonymisation;

/// <summary>Stable diagnostic codes for anonymisation. Messages are fixed text and never carry values.</summary>
public static class AnonymisationDiagnosticCodes
{
    /// <summary>
    /// The leak check found an original identifier, name, postcode or birth date in the output.
    /// The message is returned to its state before the run. The diagnostic's location names the field;
    /// its <c>category</c> sensitive argument names the kind of value, never the value.
    /// </summary>
    public const string LeakDetected = "HL7V2-ANON-0001";

    /// <summary>A date rule met a value that is not an HL7 date; the value was cleared instead.</summary>
    public const string InvalidDate = "HL7V2-ANON-0002";

    /// <summary>The message has no patient identifier, so dates were shifted by the key's fallback offset.</summary>
    public const string NoPatientIdentifier = "HL7V2-ANON-0003";

    /// <summary>A postcode rule met a value that is not a UK postcode; the value was cleared instead.</summary>
    public const string InvalidPostcode = "HL7V2-ANON-0004";

    /// <summary>An edit made by a rule failed; the message is returned to its state before the run.</summary>
    public const string EditFailed = "HL7V2-ANON-0005";
}
