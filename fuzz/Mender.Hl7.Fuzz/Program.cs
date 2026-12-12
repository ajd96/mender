using System.Buffers;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Transform;
using SharpFuzz;

// Usage: Mender.Hl7.Fuzz <target>
//   er7     ER7 parser on bytes, then read, edit and write (default)
//   escape  escape and unescape round trip
//   mllp    MLLP framer
//   path    path parser
//   transform  transform compiler, then the compiled transform on a synthetic message
// Any exception other than the documented ones is a bug: the harness lets it escape so the fuzzer records a crash.
var target = args.Length > 0 ? args[0] : "er7";

switch (target)
{
    case "er7":
        Fuzzer.LibFuzzer.Run(FuzzEr7);
        break;
    case "escape":
        Fuzzer.LibFuzzer.Run(FuzzEscape);
        break;
    case "mllp":
        Fuzzer.LibFuzzer.Run(FuzzMllp);
        break;
    case "path":
        Fuzzer.LibFuzzer.Run(FuzzPath);
        break;
    case "transform":
        Fuzzer.LibFuzzer.Run(FuzzTransform);
        break;
    default:
        Console.Error.WriteLine($"Unknown target '{target}'. Use er7, escape, mllp, path or transform.");
        return 1;
}

return 0;

static void FuzzEr7(ReadOnlySpan<byte> data)
{
    var options = new Hl7ParseOptions { Limits = new ParserLimits { MaxMessageLength = 1 << 20 } };
    var result = Hl7V2Parser.Default.Parse(data, options);
    if (!result.IsSuccess)
    {
        return;
    }

    using var message = result.Value;
    _ = message.ToEr7String();
    _ = message.Get("PID-3[2].1.1").Text;
    _ = message.GetAll("OBX[*]-5");
    _ = message.Set("PID-5.1", "FUZZ|^~\\&");
    _ = message.AddSegment("ZFZ").Set("1", "X");
    var written = message.ToEr7String();

    // Whatever was parsed and edited must parse again.
    var again = Hl7V2Parser.Default.Parse(written, options);
    if (!again.IsSuccess)
    {
        throw new InvalidOperationException("A written message failed to re-parse: " + string.Join("; ", again.Diagnostics));
    }

    again.Value.Dispose();
}

static void FuzzEscape(ReadOnlySpan<byte> data)
{
    var text = System.Text.Encoding.UTF8.GetString(data);
    var d = EncodingCharacters.Default;
    _ = Hl7Escaping.Unescape(text, d);
    _ = Hl7Escaping.ToHtml(text, d);
    if (Hl7Escaping.Unescape(Hl7Escaping.Escape(text, d), d) != text)
    {
        throw new InvalidOperationException("Escape/Unescape did not round-trip.");
    }
}

static void FuzzMllp(ReadOnlySpan<byte> data)
{
    var buffer = new ReadOnlySequence<byte>(data.ToArray());
    while (MllpFraming.TryReadFrame(ref buffer, 64 * 1024, out var payload, out _) == MllpFrameStatus.Frame)
    {
        _ = payload.Length;
    }
}

static void FuzzPath(ReadOnlySpan<byte> data)
{
    var text = System.Text.Encoding.UTF8.GetString(data);
    if (Hl7Path.TryParse(text, out var path, out _))
    {
        var round = Hl7Path.Parse(path.ToString());
        if (!round.Equals(path))
        {
            throw new InvalidOperationException("Path did not round-trip.");
        }
    }
}

static void FuzzTransform(ReadOnlySpan<byte> data)
{
    var compiled = s_transformCompiler.Compile(data);
    if (!compiled.IsSuccess)
    {
        return;
    }

    using var message = Hl7V2Parser.Default.Parse(FuzzMessages.Oru).Value!;
    var before = message.ToEr7String();
    var result = compiled.Value.Apply(message);

    // A rejected transform must leave the message exactly as it was.
    if (!result.Succeeded && message.ToEr7String() != before)
    {
        throw new InvalidOperationException("A rejected transform changed the message.");
    }

    _ = compiled.Value.DryRun(message);
}

internal static partial class Program
{
    private static readonly TransformCompiler s_transformCompiler = new(
        new TransformCompilerOptions
        {
            RegexTimeout = TimeSpan.FromMilliseconds(50),
            DefaultBudget = new TransformBudget { MaxOperations = 2_000, MaxDuration = TimeSpan.FromSeconds(2) },
        },
        valueMaps: [new InMemoryValueMap("facility-codes", new Dictionary<string, string> { ["LAB"] = "PATH-LAB", ["NHS"] = "NHS|E" })]);
}

internal static class FuzzMessages
{
    // Synthetic data only.
    public const string Oru =
        "MSH|^~\\&|LAB|LABFAC|EPR|HOSP|20240502083000||ORU^R01|LAB00042|P|2.3\r" +
        "PID|1||200002^^^LAB^MR~9990000018^^^NHS^NH||SAMPLE^JORDAN||19750615|F\r" +
        "OBR|1|ORD1|FIL1|CBC^Full blood count^L|||20240502080000\r" +
        "OBX|1|NM|HB^Haemoglobin^L||135|g/L|120-160|N|||F\r" +
        "OBX|2|ST|NOTE^Note^L||Text \\F\\ here||||||F\r" +
        "ZPI|1|LOCAL\r";
}
