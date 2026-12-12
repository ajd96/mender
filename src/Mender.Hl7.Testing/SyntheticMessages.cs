namespace Mender.Hl7.Testing;

/// <summary>
/// Synthetic v2 messages for tests. Every name, identifier and address is invented: never put real
/// patient data in tests (CLAUDE.md rule). Segments are terminated with <c>\r</c>.
/// </summary>
public static class SyntheticMessages
{
    /// <summary>ADT^A01 (admit) in v2.5.1 with repeating identifiers, a Z-segment and an escaped value.</summary>
    public static string AdtA01V251 { get; } = Join(
        @"MSH|^~\&|SENDAPP|SENDFAC|RECVAPP|RECVFAC|20240501123000+0100||ADT^A01^ADT_A01|MSG00001|P|2.5.1|||AL|NE||UNICODE UTF-8",
        "EVN|A01|20240501123000",
        @"PID|1||100001^^^HOSP^MR~9990000018^^^NHS^NH||TESTPATIENT^ALEX^J^^MX||19800101|U|||1 TEST STREET^^TESTTOWN^^TE1 1ST^GBR||01000000000|||||||||||||||||N",
        "NK1|1|TESTKIN^SAM|PAR",
        "PV1|1|I|WARD1^BED2^ROOM3||||D001^DOCTOR^TEST|||MED||||||||V0001",
        @"OBX|1|ST|NOTE^Note^L||Value with \F\ and \S\ escapes||||||F",
        "ZPI|1|LOCAL-EXTENSION");

    /// <summary>ORU^R01 (lab result) in v2.3 with two observations.</summary>
    public static string OruR01V23 { get; } = Join(
        @"MSH|^~\&|LAB|LABFAC|EPR|HOSP|20240502083000||ORU^R01|LAB00042|P|2.3",
        "PID|1||200002^^^LAB^MR||SAMPLE^JORDAN||19750615|F",
        "OBR|1|ORD1|FIL1|CBC^Full blood count^L|||20240502080000",
        "OBX|1|NM|HB^Haemoglobin^L||135|g/L|120-160|N|||F",
        "OBX|2|NM|WBC^White cell count^L||7.2|10*9/L|4.0-11.0|N|||F");

    /// <summary>ADT^A08 in v2.1: no structure ID and no character set.</summary>
    public static string AdtA08V21 { get; } = Join(
        @"MSH|^~\&|OLDAPP|OLDFAC|NEWAPP|NEWFAC|198901011200||ADT^A08|OLD001|P|2.1",
        "EVN|A08|198901011200",
        "PID|||300003||OLDSTYLE^TEST||19500101|M");

    /// <summary>ADT^A01 in v2.9 with the v2.7+ truncation character in MSH-2.</summary>
    public static string AdtA01V29 { get; } = Join(
        @"MSH|^~\&#|SENDAPP|SENDFAC|RECVAPP|RECVFAC|20240501123000||ADT^A01^ADT_A01|MSG29001|P|2.9",
        "EVN||20240501123000",
        "PID|1||400004^^^HOSP^MR||NEWSTYLE^CASEY||20000229|X");

    /// <summary>A message with non-standard delimiters (<c>!@#$%</c>).</summary>
    public static string CustomDelimiters { get; } = Join(
        "MSH!@#$%!APP!FAC!RAPP!RFAC!20240501120000!!ADT@A01!CUST01!P!2.4",
        "PID!1!!500005@@@HOSP@MR!!CUSTOM@DELIMS");

    /// <summary>An HL7 batch file: FHS/BHS envelope around two messages.</summary>
    public static string BatchFile { get; } = Join(
        @"FHS|^~\&|BATCHAPP|BATCHFAC|||20240503000000",
        @"BHS|^~\&|BATCHAPP|BATCHFAC|||20240503000000",
        @"MSH|^~\&|A|B|C|D|20240503000001||ADT^A01|B0001|P|2.5.1",
        "PID|1||600006^^^HOSP^MR||BATCH^ONE",
        @"MSH|^~\&|A|B|C|D|20240503000002||ADT^A01|B0002|P|2.5.1",
        "PID|1||700007^^^HOSP^MR||BATCH^TWO",
        "BTS|2",
        "FTS|1");

    /// <summary>All single messages, for parameterised tests.</summary>
    public static IReadOnlyList<string> All { get; } = [AdtA01V251, OruR01V23, AdtA08V21, AdtA01V29, CustomDelimiters];

    private static string Join(params string[] segments) => string.Join('\r', segments) + "\r";
}
