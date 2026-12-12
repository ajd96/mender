using System.Buffers;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;

// NF-AOT-01 smoke test: exercises parsing, editing, writing, ACKs and MLLP framing under Native AOT.
// Publish with `dotnet publish -c Release` and run the native executable.
var failures = 0;

void Check(bool condition, string what)
{
    if (!condition)
    {
        failures++;
        Console.Error.WriteLine("FAIL: " + what);
    }
}

using (var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!)
{
    Check(message.Version == Hl7Version.V251, "version");
    Check(message.Get("PID-3[2].1").Text == "9990000018", "read repetition");
    Check(message.Set("PID-5.1", "SMITH|JR").Succeeded, "set");
    Check(message.Get("PID-5.1").Text == "SMITH|JR", "read back");
    message.AddSegment("ZAB").Set("1", "A");
    Check(message.ToEr7String().Contains("SMITH\\F\\JR", StringComparison.Ordinal), "escaped output");

    using var ack = AckFactory.Default.Create(message, Hl7Outcome.Accept);
    Check(ack.Get("MSA-2").Text == "MSG00001", "ack correlation");

    var framed = MllpFraming.Frame(Encoding.UTF8.GetBytes(ack.ToEr7String()));
    var sequence = new ReadOnlySequence<byte>(framed);
    Check(MllpFraming.TryReadFrame(ref sequence, 1 << 20, out var payload, out _) == MllpFrameStatus.Frame, "framing");
    using var reparsed = Hl7V2Parser.Default.Parse(payload).Value!;
    Check(reparsed.Get("MSA-1").Text == "AA", "application ack");
}

foreach (var text in SyntheticMessages.All)
{
    using var m = Hl7V2Parser.Default.Parse(text).Value!;
    Check(m.ToEr7String() == text, "round trip " + m.MessageType);
}

Check(Hl7DateTime.TryParse("20240501123045.1234+0100", out var dt) && dt.ToString() == "20240501123045.1234+0100", "date/time");

if (failures > 0)
{
    Console.Error.WriteLine($"AOT smoke test failed: {failures} checks.");
    return 1;
}

Console.WriteLine("AOT smoke test passed");
return 0;
