using System.Net;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.File;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Mender.Hl7.V2.Anonymisation;
using Mender.Hl7.V2.Transform;

namespace Mender.Hl7.Docs.Tests;

/// <summary>
/// The recipes in docs/cookbook.md, compiled and run. Each test is one recipe; the code between the
/// "recipe" markers is what the cookbook shows. Change both together.
/// </summary>
public sealed class CookbookTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mender-docs-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Parse_and_check_diagnostics()
    {
        var er7 = SyntheticMessages.AdtA01V251;

        // recipe: parse
        var result = Hl7V2Parser.Default.Parse(er7);
        if (!result.IsSuccess)
        {
            foreach (var d in result.Diagnostics)
            {
                Console.WriteLine($"{d.Code} at {d.Location}: {d.Message}"); // fixed text, never message content
            }

            return;
        }

        using var message = result.Value;
        Console.WriteLine($"{message.MessageType} v{message.Version}, control id {message.ControlId}");
        // end recipe

        Assert.Equal(("ADT^A01^ADT_A01", Hl7Version.V251, "MSG00001"), (message.MessageType, message.Version, message.ControlId));
    }

    [Fact]
    public void Parse_strictly()
    {
        // recipe: strict
        var strict = new Hl7V2Parser(new Hl7ParseOptions { Mode = ParseMode.Strict });
        var result = strict.Parse("PID|1||123");   // no MSH segment
        // result.IsSuccess is false; result.Diagnostics says why
        // end recipe

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
    }

    [Fact]
    public void Read_values()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: read
        var family = message.Get("PID-5.1").Text;              // "TESTPATIENT"
        var nhsNumber = message.Get("PID-3[2].1").Text;        // second repetition: "9990000018"
        var escaped = message.Get("OBX-5");
        var plain = escaped.Text;                              // "Value with | and ^ escapes" (unescaped)
        var wire = escaped.Raw;                                // "Value with \F\ and \S\ escapes"
        var missing = message.Get("NTE-3").Exists;             // false: no NTE segment
        var identifiers = message.GetAll("PID-3[*].1")         // every repetition
            .Select(v => v.Text)
            .ToList();                                         // ["100001", "9990000018"]
        // end recipe

        Assert.Equal("TESTPATIENT", family);
        Assert.Equal("9990000018", nhsNumber);
        Assert.Equal("Value with | and ^ escapes", plain);
        Assert.Equal(@"Value with \F\ and \S\ escapes", wire);
        Assert.False(missing);
        Assert.Equal(["100001", "9990000018"], identifiers);
    }

    [Fact]
    public void Empty_null_and_present()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: states
        message.Set("PID-8", "F").EnsureSucceeded();       // Present: F
        message.Clear("PID-13").EnsureSucceeded();         // Empty: nothing between the delimiters
        message.SetNull("PID-14").EnsureSucceeded();       // Null: "" (delete the receiver's copy)

        var state = message.Get("PID-14").State;           // Hl7ValueState.Null
        var refused = message.Set("PID-15", "\"\"");       // literal "" is refused: use SetNull
        // end recipe

        Assert.Equal(Hl7ValueState.Null, state);
        Assert.Equal(Hl7ValueState.Empty, message.Get("PID-13").State);
        Assert.False(refused.Succeeded);
        Assert.Equal("HL7V2-EDIT-0003", refused.Diagnostic!.Code);
    }

    [Fact]
    public void Edit_values_safely()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: edit
        message.Set("PID-5.1", "O'BRIEN|SMITH").EnsureSucceeded();   // escaped for you: O'BRIEN\F\SMITH
        message.Set("PID-11.5", "AB1 2CD").EnsureSucceeded();

        var result = message.Set("MSH-2", "!@#$");                   // delimiters can't be set by path
        if (!result.Succeeded)
        {
            Console.WriteLine(result.Diagnostic!.Code);              // the message is unchanged
        }

        var output = message.ToEr7String();                          // untouched bytes are copied unchanged
        // end recipe

        Assert.Contains(@"O'BRIEN\F\SMITH", output, StringComparison.Ordinal);
        Assert.False(result.Succeeded);
        Hl7Assert.UntouchedSegmentsIdentical(SyntheticMessages.AdtA01V251, output, "PID");
    }

    [Fact]
    public void Repetitions()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: repetitions
        var index = message.AppendRepetition("PID-3");                 // 3: a new, empty third identifier
        message.Set($"PID-3[{index}].1", "A12345").EnsureSucceeded();
        message.Set($"PID-3[{index}].5", "PI").EnsureSucceeded();
        message.RemoveRepetition("PID-3", 2).EnsureSucceeded();        // drop the second
        // end recipe

        Assert.Equal(["100001", "A12345"], message.GetAll("PID-3[*].1").Select(v => v.Text));
    }

    [Fact]
    public void Segments()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;

        // recipe: segments
        foreach (var segment in message.Segments.Where(s => s.SegmentId == "OBX"))
        {
            // Paths relative to a segment; the handle stays valid while other segments change.
            if (message.Get(segment, "3.1").Text == "HB")
            {
                message.Set(segment, "6.3", "UCUM").EnsureSucceeded();
            }
        }

        var pid = message.Segments.First(s => s.SegmentId == "PID");
        message.InsertSegmentAfter(pid, "ZPI")
            .Set("1", "1")
            .Set("2.2", "LOCAL");

        var removed = message.RemoveSegments("NTE");                  // every NTE; returns the count
        // end recipe

        Assert.Equal("UCUM", message.Get("OBX[1]-6.3").Text);
        Assert.Equal("LOCAL", message.Get("ZPI-2.2").Text);
        Assert.Equal(0, removed);
        Assert.Equal(["MSH", "PID", "ZPI", "OBR", "OBX", "OBX"], message.Segments.Select(s => s.SegmentId));
    }

    [Fact]
    public void Build_a_message()
    {
        // recipe: build
        using var message = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A08^ADT_A01")
            .Set("MSH-3", "EPR")
            .Set("MSH-4", "HOSP")
            .AddSegment("EVN", evn => evn.Set("2", "20260101120000"))
            .AddSegment("PID", pid => pid
                .Set("3[1].1", "100001")
                .Set("3[1].5", "MR")
                .Set("5.1", "TESTPATIENT")
                .Set("5.2", "ALEX"))
            .Build();

        var er7 = message.ToEr7String();   // MSH-7 and MSH-10 are filled in for you
        // end recipe

        Assert.StartsWith(@"MSH|^~\&|EPR|HOSP|", er7, StringComparison.Ordinal);
        Assert.Equal("TESTPATIENT", message.Get("PID-5.1").Text);
        Assert.False(string.IsNullOrEmpty(message.ControlId));
    }

    [Fact]
    public void Acknowledge()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: ack
        using var ack = AckFactory.Default.Create(message, Hl7Outcome.Accept);           // MSA|AA|MSG00001

        using var error = AckFactory.Default.Create(message, Hl7Outcome.Error, new AckOptions
        {
            ErrorText = "Unknown ward",
            ErrorCode = Hl7ErrorCodes.TableValueNotFound,                                  // 103
            ErrorLocation = "PV1-3",
        });
        // end recipe

        Assert.Equal(("AA", "MSG00001"), (ack.Get("MSA-1").Text, ack.Get("MSA-2").Text));
        Assert.Equal("AE", error.Get("MSA-1").Text);
        Assert.Contains("Unknown ward", error.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_a_batch_file()
    {
        var path = Path.Combine(_dir, "batch.hl7");
        await File.WriteAllTextAsync(path, SyntheticMessages.BatchFile, Ct);
        var controlIds = new List<string>();

        // recipe: batch
        using var reader = new StreamReader(path);
        await foreach (var result in Hl7V2Parser.Default.ParseBatchAsync(reader, cancellationToken: Ct))
        {
            if (!result.IsSuccess)
            {
                continue;                       // one bad message does not stop the file
            }

            using var message = result.Value;
            controlIds.Add(message.ControlId);  // B0001, B0002
        }
        // end recipe

        Assert.Equal(["B0001", "B0002"], controlIds);
    }

    [Fact]
    public async Task Send_and_receive_over_MLLP()
    {
        // recipe: mllp
        // Receiver: accept every message; the server sends the ACK.
        await using var server = new MllpServer(
            new MllpServerOptions { Name = "lab-in", BindAddress = "127.0.0.1", Port = 0, Tls = TlsMode.None },
            new AcceptAll());
        await server.StartAsync(Ct);

        // Sender: one pooled connection with retries; the ACK is checked against MSH-10.
        await using var client = new MllpClient(new MllpClientOptions
        {
            Host = "127.0.0.1",
            Port = server.LocalEndPoint!.Port,
            Tls = TlsMode.None,                 // loopback only; use TLS everywhere else
        });

        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
        var sent = await client.SendAndReceiveAckAsync(message, Ct);
        if (sent.IsSuccess)
        {
            using var ack = sent.Value;
            Console.WriteLine(ack.Get("MSA-1").Text);   // AA
        }
        // end recipe

        Assert.True(sent.IsSuccess, string.Join("; ", sent.Diagnostics));
    }

    // recipe: handler
    internal sealed class AcceptAll : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            if (context.Message.Get("PID-3.1").Exists)
            {
                return ValueTask.FromResult(HandlerResult.Accept());
            }

            // AE with an ERR segment; no message content in the text.
            return ValueTask.FromResult(HandlerResult.Error("Patient identifier missing", Hl7ErrorCodes.RequiredFieldMissing));
        }
    }
    // end recipe

    [Fact]
    public void Transform_messages_with_JSON()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;

        // recipe: transform
        var compiler = new TransformCompiler(valueMaps:
        [
            new InMemoryValueMap("facilities", new Dictionary<string, string> { ["LAB"] = "PATH-LAB" }),
        ]);

        var compiled = compiler.Compile("""
            {
              "transform": "lab-in-normalise",
              "appliesTo": { "messageTypes": ["ORU^R01"] },
              "steps": [
                { "set": { "path": "MSH-5", "value": "EPR" } },
                { "map": { "path": "PID-3.4", "table": "facilities" } },
                { "set": { "path": "OBX[*]-6.3", "value": "UCUM", "when": "OBX-2 == 'NM'" } },
                { "remove": { "segment": "ZPI" } }
              ]
            }
            """);
        if (!compiled.IsSuccess)
        {
            throw new InvalidOperationException(string.Join("; ", compiled.Diagnostics));   // fails at startup, not per message
        }

        var transform = compiled.Value;
        var preview = transform.DryRun(message);          // what would change: paths and kinds, no values
        var applied = transform.Apply(message);           // all steps, or none if any step is rejected
        // end recipe

        Assert.True(preview.IsDryRun);
        Assert.Equal(TransformOutcome.Applied, applied.Outcome);
        Assert.Equal(("EPR", "PATH-LAB", "UCUM"), (message.Get("MSH-5").Text, message.Get("PID-3.4").Text, message.Get("OBX[2]-6.3").Text));
    }

    [Fact]
    public void Make_test_data()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        var keyFromSecrets = Convert.ToBase64String(new byte[32]);

        // recipe: anonymise
        var key = AnonymisationKey.FromBase64(keyFromSecrets);       // from configuration secrets, never source code
        var anonymiser = new Anonymiser(AnonymisationProfile.UkTestData(), new AnonymiserOptions(key));

        var report = anonymiser.Anonymise(message);                  // edits in place
        if (!report.Succeeded)
        {
            // A leak or a failed edit: the message is back as it was. Never send it on.
            foreach (var leak in report.Leaks)
            {
                Console.WriteLine($"{leak.Category} left at {leak.Location}");
            }
        }

        var testData = message.ToEr7String();
        // end recipe

        Assert.True(report.Succeeded);
        Assert.DoesNotContain("TESTPATIENT", testData, StringComparison.Ordinal);
        Assert.DoesNotContain("ZPI", testData, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_changes()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: changes
        message.Set("PID-8", "F").EnsureSucceeded();
        message.RemoveSegments("ZPI");

        foreach (var change in message.Changes)
        {
            Console.WriteLine($"{change.Kind} {change.Path}");   // paths and kinds only, no values by default
        }
        // end recipe

        Assert.Equal(2, message.Changes.Count);
        Assert.True(message.IsModified);
    }

    [Fact]
    public void Dates_and_times()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        // recipe: dates
        if (Hl7DateTime.TryParse(message.Get("MSH-7").Text, out var sent))
        {
            var when = sent.ToDateTimeOffset();                 // 2024-05-01 12:30:00 +01:00
            var precision = sent.Precision;                     // Second
        }

        var now = Hl7DateTime.FromDateTimeOffset(DateTimeOffset.UtcNow);
        message.Set("EVN-2", now.ToString()).EnsureSucceeded();
        // end recipe

        Assert.True(Hl7DateTime.TryParse(message.Get("MSH-7").Text, out var parsed));
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 12, 30, 0, TimeSpan.FromHours(1)), parsed.ToDateTimeOffset());
    }

    [Fact]
    public async Task Exchange_files()
    {
        var outbox = Path.Combine(_dir, "out");
        var inbox = outbox;
        var errors = Path.Combine(_dir, "errors");
        var acks = Path.Combine(_dir, "acks");
        Directory.CreateDirectory(outbox);
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;

        // recipe: files
        // Writer: the file appears under its final name only when complete.
        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = outbox });
        await writer.WriteAsync(message, Ct);

        // Reader: picks up stable files, writes ACK files, then deletes or archives each file.
        await using var listener = new FileListener(
            new FileListenerOptions
            {
                InboxDirectory = inbox,
                ErrorDirectory = errors,
                AckDirectory = acks,
                CompletionAction = FileCompletionAction.Delete,
                StableFor = TimeSpan.Zero,
            },
            new AcceptAll());
        var receipts = await listener.ProcessPendingAsync(Ct);     // or RunAsync to keep watching
        // end recipe

        var receipt = Assert.Single(receipts);
        Assert.Equal((FileOutcome.Completed, 1, 1), (receipt.Outcome, receipt.Messages, receipt.Accepted));
        Assert.Single(Directory.GetFiles(acks));
    }

    [Fact]
    public void Golden_file_tests()
    {
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        message.Set("PID-8", "F").EnsureSucceeded();
        var goldenPath = Path.Combine(_dir, "adt-a01.golden.txt");
        File.WriteAllText(goldenPath, Hl7Snapshot.ToText(message));

        // recipe: testing
        Hl7Assert.RoundTripsExactly(SyntheticMessages.AdtA01V251);        // parse + write gives the same bytes
        Hl7Assert.MatchesGoldenFile(message, goldenPath);                // one line per field; MENDER_ACCEPT_GOLDEN=1 rewrites
        // end recipe
    }
}
