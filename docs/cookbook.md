# Cookbook

Working code for common tasks. Every sample here is compiled and run by `tests/Mender.Hl7.Docs.Tests`, against the synthetic messages in `Mender.Hl7.Testing`. The comments show the values those messages give.

- [Parsing](#parsing): [parse and check diagnostics](#parse-and-check-diagnostics), [parse strictly](#parse-strictly), [read a batch file](#read-a-batch-file)
- [Reading](#reading): [read values](#read-values), [dates and times](#dates-and-times)
- [Editing](#editing): [edit values](#edit-values), [empty, null and present](#empty-null-and-present), [repetitions](#repetitions), [segments](#segments), [audit changes](#audit-changes)
- [Building and acknowledging](#building-and-acknowledging): [build a message](#build-a-message), [acknowledge a message](#acknowledge-a-message)
- [Exchanging messages](#exchanging-messages): [MLLP](#send-and-receive-over-mllp), [write a handler](#write-a-handler), [host listeners and clients](#host-listeners-and-clients), [files](#exchange-files)
- [Transforming](#transforming): [JSON transforms](#transform-messages-with-json)
- [Test data and tests](#test-data-and-tests): [anonymise](#make-test-data-from-live-shaped-messages), [golden files](#round-trip-and-golden-file-tests)

## Parsing

### Parse and check diagnostics

<!-- recipe: parse -->
```csharp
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
```

`Hl7V2Parser.Default` is lenient and thread-safe. Parse from a `string`, a `ReadOnlySpan<char>` or bytes; byte input uses MSH-18 to pick the character set.

### Parse strictly

<!-- recipe: strict -->
```csharp
var strict = new Hl7V2Parser(new Hl7ParseOptions { Mode = ParseMode.Strict });
var result = strict.Parse("PID|1||123");   // no MSH segment
// result.IsSuccess is false; result.Diagnostics says why
```

### Read a batch file

`ParseBatchAsync` streams the messages in a file one at a time, with or without FHS and BHS headers, so a large file never sits in memory whole.

<!-- recipe: batch -->
```csharp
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
```

## Reading

### Read values

<!-- recipe: read -->
```csharp
var family = message.Get("PID-5.1").Text;              // "TESTPATIENT"
var nhsNumber = message.Get("PID-3[2].1").Text;        // second repetition: "9990000018"
var escaped = message.Get("OBX-5");
var plain = escaped.Text;                              // "Value with | and ^ escapes" (unescaped)
var wire = escaped.Raw;                                // "Value with \F\ and \S\ escapes"
var missing = message.Get("NTE-3").Exists;             // false: no NTE segment
var identifiers = message.GetAll("PID-3[*].1")         // every repetition
    .Select(v => v.Text)
    .ToList();                                         // ["100001", "9990000018"]
```

### Dates and times

`Hl7DateTime` keeps the precision the sender used (year, month, day, hour, minute, second or fraction) and the time zone offset, if any.

<!-- recipe: dates -->
```csharp
if (Hl7DateTime.TryParse(message.Get("MSH-7").Text, out var sent))
{
    var when = sent.ToDateTimeOffset();                 // 2024-05-01 12:30:00 +01:00
    var precision = sent.Precision;                     // Second
}

var now = Hl7DateTime.FromDateTimeOffset(DateTimeOffset.UtcNow);
message.Set("EVN-2", now.ToString()).EnsureSucceeded();
```

## Editing

### Edit values

<!-- recipe: edit -->
```csharp
message.Set("PID-5.1", "O'BRIEN|SMITH").EnsureSucceeded();   // escaped for you: O'BRIEN\F\SMITH
message.Set("PID-11.5", "AB1 2CD").EnsureSucceeded();

var result = message.Set("MSH-2", "!@#$");                   // delimiters can't be set by path
if (!result.Succeeded)
{
    Console.WriteLine(result.Diagnostic!.Code);              // the message is unchanged
}

var output = message.ToEr7String();                          // untouched bytes are copied unchanged
```

### Empty, null and present

See [value states](concepts.md#value-states) for why this matters.

<!-- recipe: states -->
```csharp
message.Set("PID-8", "F").EnsureSucceeded();       // Present: F
message.Clear("PID-13").EnsureSucceeded();         // Empty: nothing between the delimiters
message.SetNull("PID-14").EnsureSucceeded();       // Null: "" (delete the receiver's copy)

var state = message.Get("PID-14").State;           // Hl7ValueState.Null
var refused = message.Set("PID-15", "\"\"");       // literal "" is refused: use SetNull
```

### Repetitions

<!-- recipe: repetitions -->
```csharp
var index = message.AppendRepetition("PID-3");                 // 3: a new, empty third identifier
message.Set($"PID-3[{index}].1", "A12345").EnsureSucceeded();
message.Set($"PID-3[{index}].5", "PI").EnsureSucceeded();
message.RemoveRepetition("PID-3", 2).EnsureSucceeded();        // drop the second
```

### Segments

<!-- recipe: segments -->
```csharp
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
```

### Audit changes

<!-- recipe: changes -->
```csharp
message.Set("PID-8", "F").EnsureSucceeded();
message.RemoveSegments("ZPI");

foreach (var change in message.Changes)
{
    Console.WriteLine($"{change.Kind} {change.Path}");   // paths and kinds only, no values by default
}
```

## Building and acknowledging

### Build a message

<!-- recipe: build -->
```csharp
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
```

### Acknowledge a message

`AckFactory` writes MSA and, for errors, ERR in the form the message's version expects. Error codes come from HL7 table 0357 (`Hl7ErrorCodes`).

<!-- recipe: ack -->
```csharp
using var ack = AckFactory.Default.Create(message, Hl7Outcome.Accept);           // MSA|AA|MSG00001

using var error = AckFactory.Default.Create(message, Hl7Outcome.Error, new AckOptions
{
    ErrorText = "Unknown ward",
    ErrorCode = Hl7ErrorCodes.TableValueNotFound,                                  // 103
    ErrorLocation = "PV1-3",
});
```

## Exchanging messages

### Send and receive over MLLP

`MllpClient` keeps a pool of connections, retries failed connections with back-off (never once the message may have been sent, unless you set `RetryAfterSend`), opens a circuit after repeated failures and checks that the ACK's MSA-2 matches the message's MSH-10. A failure is a diagnostic: `MLLP-0002` means the message may have arrived but no ACK came back, so check before you resend.

<!-- recipe: mllp -->
```csharp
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
```

### Write a handler

A handler decides the outcome; the server or file listener builds and sends the ACK. `HandlerResult.Error` gives an AE and `HandlerResult.Reject` an AR. If a handler throws, the sender gets an AE with fixed text and the exception is logged.

<!-- recipe: handler -->
```csharp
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
```

### Host listeners and clients

In a .NET host, register listeners, transforms and clients by name. Options are validated when the host starts, and the listeners start and stop with the host.

<!-- recipe: hosting -->
```csharp
builder.Services
    .AddHl7V2(o => o.Mode = ParseMode.Lenient)
    .AddHl7TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [transformsDirectory] })
    .AddHl7TransformFile("lab-in", Path.Combine(transformsDirectory, "lab-in.json"));

builder.Services
    .AddHl7MllpServer("lab-in", o =>
    {
        o.BindAddress = "127.0.0.1";
        o.Port = 0;                       // a fixed port such as 2575 in production
        o.Tls = TlsMode.None;             // loopback only; set ServerCertificate otherwise
    })
    .UseTransform("lab-in")               // runs before the handler; a rejection becomes an AR
    .AddHandler<LabResultHandler>();

builder.Services.AddHl7MllpClient("epr-out", o =>
{
    o.Host = "127.0.0.1";
    o.Port = 2575;
    o.Tls = TlsMode.None;
});

builder.Services.AddHealthChecks().AddCheck<Hl7ListenerHealthCheck>("hl7");
```

For a listener that is reachable from outside your own network, tighten the defaults. With the defaults (`MaxFrameBytes` 16 MB, `MaxConnections` 100), up to about 1.6 GB of frames can be in flight at once. Size the limits to the feed:

| Setting | Default | Suggested for an exposed listener |
| --- | --- | --- |
| `MaxFrameBytes` | 16 MB | 2 MB, or the largest message the feed really sends (embedded documents in OBX-5 are the usual reason to go higher) |
| `MaxConnections` | 100 | The number of senders you expect, plus a margin; 20 is plenty for most feeds |
| `FrameTimeout` | 30 s | 10 s |
| `IdleTimeout` | 5 min | 1 min, unless senders keep connections open between messages |
| `AllowedRemoteAddresses` | any | The senders' addresses |
| `RequireClientCertificate` | off | On, with a `ClientCertificateValidator` that accepts only known senders |

With 2 MB frames and 20 connections, at most about 40 MB of frames can be in flight. Lower the parser limits in `ParseOptions.Limits` to match if messages are small.

Named clients are keyed services:

<!-- recipe: named-client -->
```csharp
var epr = host.Services.GetRequiredKeyedService<IMllpClient>("epr-out");
```

To serve MLLP from an ASP.NET Core app next to HTTP, use `listenOptions.UseHl7Mllp()` from `Mender.Hl7.Transport.Mllp.Kestrel`; `samples/KestrelMllp` shows it.

### Exchange files

For systems that drop files in a shared folder. The writer writes to a temporary name and renames it when done, so a reader never sees half a file. The listener waits until a file has stopped changing, moves bad files to the error folder with an `.errors.txt` next to them, and writes one ACK file per input file. `AddHl7FileListener` in `Mender.Hl7.Hosting` runs it as a hosted service.

<!-- recipe: files -->
```csharp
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
```

## Transforming

### Transform messages with JSON

A transform is a list of steps in JSON, compiled once at startup. Applying it is atomic: if any step is rejected, the message goes back to how it was.

<!-- recipe: transform -->
```csharp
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
```

| Step | Does |
| --- | --- |
| `set`, `clear`, `null` | Write a value, empty a position, or write HL7 null. |
| `copy`, `move` | Copy or move a value between paths. |
| `map` | Look a value up in a named value map (`InMemoryValueMap` or `CsvValueMap`). `onMissing` is `keep`, `clear`, `null`, `default` or `reject`. |
| `replace` | Regex replace within a value (non-backtracking, with a timeout). |
| `add`, `remove`, `moveSegment` | Add, remove or move segments. |
| `forEach` | Run nested steps for each segment or repetition. |
| `custom` | Run an `ITransformStep` registered by name. |

Any step can have a `when` condition, such as `OBX-2 == 'NM'`, `exists PID-2.1`, `not PID-8 in ['M', 'F']` or `MSH-4 startsWith 'LAB'`. With `"policy": "strict"`, a step that finds nothing to change rejects the whole transform. `transforms/samples/lab-in-normalise.json` is a longer example, and `src/Mender.Hl7.V2.Transform/schema/transform.schema.json` is the schema for editors.

## Test data and tests

### Make test data from live-shaped messages

The `uk-test-data` profile replaces names, NHS numbers, addresses, postcodes and phone numbers with consistent pseudonyms, shifts every date for a patient by the same offset and removes Z segments. The same key gives the same output, so related messages stay related. Afterwards a leak check looks for any original identifier left in the message.

<!-- recipe: anonymise -->
```csharp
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
```

Keep the key secret: anyone who holds it can link the pseudonyms back to the people in the source data.

### Round-trip and golden-file tests

<!-- recipe: testing -->
```csharp
Hl7Assert.RoundTripsExactly(SyntheticMessages.AdtA01V251);        // parse + write gives the same bytes
Hl7Assert.MatchesGoldenFile(message, goldenPath);                // one line per field; MENDER_ACCEPT_GOLDEN=1 rewrites
```
