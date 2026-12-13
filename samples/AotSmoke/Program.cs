using System.Buffers;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Mender.Hl7.V2.Anonymisation;
using Mender.Hl7.V2.Transform;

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

// WP-4.6: compile and run a transform, with no typed-model package in the app.
var transform = new TransformCompiler(valueMaps: [new InMemoryValueMap("facilities", new Dictionary<string, string> { ["LAB"] = "PATH-LAB" })]).Compile("""
    {
      "transform": "aot-smoke",
      "appliesTo": { "messageTypes": ["ORU^R01"] },
      "steps": [
        { "set": { "path": "MSH-5", "value": "EPR" } },
        { "forEach": { "segment": "OBX", "when": "OBX-2 == 'NM' and OBX-3.1 in ['HB', 'WBC']", "steps": [
          { "set": { "path": "OBX-6.3", "value": "UCUM" } } ] } },
        { "copy": { "from": "PID-3.1", "to": "PID-2.1", "when": "not exists PID-2.1" } },
        { "map": { "path": "PID-3.4", "table": "facilities" } },
        { "replace": { "path": "OBX[*]-6.1", "pattern": "^(\\d+)\\*(\\d+)/L$", "with": "$1e$2/l" } }
      ]
    }
    """);
Check(transform.IsSuccess, "transform compiles");
using (var oru = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!)
{
    var applied = transform.Value!.Apply(oru);
    Check(applied.Outcome == TransformOutcome.Applied && applied.Changes.Count == 6, "transform applies");
    Check(oru.Get("PID-3.4").Text == "PATH-LAB" && oru.Get("OBX[2]-6.1").Text == "10e9/l", "map and replace");
    Check(oru.Get("OBX[2]-6.3").Text == "UCUM" && oru.Get("PID-2.1").Text == "200002", "transform result");
    var rejected = new TransformCompiler().Compile("""{"transform":"r","steps":[{"set":{"path":"MSH-6","value":"X"}},{"set":{"path":"PID-5.1","value":"\"\""}}]}""").Value!.Apply(oru);
    Check(rejected.Outcome == TransformOutcome.Rejected && oru.Get("MSH-6").Text == "HOSP", "transform rollback");
}

using (var adt = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!)
{
    var anonymiser = new Anonymiser(AnonymisationProfile.UkTestData(), new AnonymiserOptions(AnonymisationKey.FromBytes(new byte[32])));
    var anonymised = anonymiser.Anonymise(adt);
    Check(anonymised.Succeeded && adt.Get("PID-5.1").Text == "REDACTED" && adt.Get("PID-11.5").Text == "TE1", "anonymise");
    Check(adt.Get("PID-3.1").Text.Length == 6 && adt.Get("PID-3.1").Text != "100001" && !adt.ToEr7String().Contains("ZPI"), "anonymise identifiers");
}

Check(Hl7DateTime.TryParse("20240501123045.1234+0100", out var dt) && dt.ToString() == "20240501123045.1234+0100", "date/time");

if (failures > 0)
{
    Console.Error.WriteLine($"AOT smoke test failed: {failures} checks.");
    return 1;
}

Console.WriteLine("AOT smoke test passed");
return 0;
