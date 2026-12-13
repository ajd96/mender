using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Anonymisation.Tests;

internal static class TestSupport
{
    /// <summary>A fixed 32-byte key, so expected output is stable.</summary>
    public static AnonymisationKey Key { get; } = AnonymisationKey.FromBytes(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    public static AnonymisationKey OtherKey { get; } = AnonymisationKey.FromBytes(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());

    /// <summary>
    /// A synthetic ADT with every segment the uk-test-data profile touches. All values are invented.
    /// </summary>
    public static string Rich { get; } = string.Join('\r',
        @"MSH|^~\&|SENDAPP|SENDFAC|RECVAPP|RECVFAC|20240501123000||ADT^A01^ADT_A01|RICH0001|P|2.5.1",
        "EVN|A01|20240501123000",
        "PID|1|EXT4242^^^EXT|100001^^^HOSP^MR~9990000018^^^NHS^NH|ALT7777^^^ALT|FAKENAME^MORGAN^LEE^^MX|MAIDENNAME|198001011230+0000|U|ALIASNAME^ROBIN||12 INVENTED LANE^FLAT 3^FAKETON^FAKESHIRE^TE1 1ST^GBR^H||01000000001~07000000002^PRN^CP|01000000003||||ACC9876^^^HOSP|SSN55555||MOTHERID1^^^HOSP||BIRTHVILLE||||||20240401",
        "MRG|200002^^^HOSP^MR||OLDACC1^^^HOSP|OLDPID1^^^HOSP|||PRIORNAME^SAM",
        "NK1|1|KINNAME^JESSIE|SPO|5 KIN STREET^^KINTOWN^^TE2 2ND|01000000004|01000000005||||||||||19820303",
        "PV1|1|I|WARD1^BED2^ROOM3||||D001^DOCWHO^ADA|R002^REFNAME^BO|C003^CONSNAME^CY|MED|||||||A004^ADMITNAME^DEE|||||||||||||||||||||||||||20240501|20240510",
        "GT1|1|GUAR123^^^HOSP|GUARNAME^PAT||9 GUAR ROAD^^GUARTOWN^^TE3 3RD|01000000006|01000000007|19600606|||SE|GSSN999",
        "IN1|1|PLAN1|INSCO1|INSURER LTD||||||||||||INSUREDNAME^KIM||19700707|7 INS ROAD^^INSTOWN^^TE4 4TH|||||||||||||||||POLICY8888",
        "IN2|EMPID1|IN2SSN11||||MEDICARE22|MEDICAIDNAME^LOU|MEDICAID33",
        "NTE|1||Patient told nurse FAKENAME about the fall",
        "OBX|1|TX|NOTE^Note^L||Free text mentioning FAKENAME||||||F",
        "OBX|2|NM|HB^Haemoglobin^L||135|g/L|120-160|N|||F",
        "OBX|3|FT|NOTE^Note^L||Formatted text\\.br\\line two||||||F",
        "ZPI|1|LOCAL-EXTENSION",
        "ZAL|1|SAFE-CODE");

    public static Hl7Message Parse(string er7)
    {
        var result = Hl7V2Parser.Default.Parse(er7);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    public static Hl7Message ParseBytes(byte[] bytes)
    {
        var result = Hl7V2Parser.Default.Parse(bytes.AsSpan());
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    public static Anonymiser UkTestData(AnonymisationKey? key = null, UkTestDataOptions? profile = null, NhsNumberRange? range = null) =>
        new(AnonymisationProfile.UkTestData(profile), new AnonymiserOptions(key ?? Key) { NhsNumberRange = range });

    public static (string Output, AnonymisationResult Result) Run(Anonymiser anonymiser, string er7)
    {
        using var message = Parse(er7);
        var result = anonymiser.Anonymise(message);
        return (message.ToEr7String(), result);
    }

    public static string CorpusDirectory => Path.Combine(AppContext.BaseDirectory, "corpus", "v2");

    public static TheoryData<string> CorpusFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(CorpusDirectory, "*.hl7", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetRelativePath(CorpusDirectory, file));
        }

        return data;
    }

    public static TheoryData<int> SyntheticIndexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < SyntheticMessages.All.Count; i++)
        {
            data.Add(i);
        }

        return data;
    }

    /// <summary>The words of a text, as the leak check would see them.</summary>
    public static IEnumerable<string> Words(string text) =>
        System.Text.RegularExpressions.Regex.Split(text, "[^\\p{L}\\p{N}]+").Where(w => w.Length > 0);
}
