# Getting started

This page takes you from an empty project to a parsed, edited and acknowledged message, and then to a hosted MLLP listener. It takes about ten minutes.

## 1. Add Mender

You need the .NET 10 SDK. Mender is not on NuGet yet, so build the packages from this repository and add them from a local folder:

```bash
git clone https://github.com/ajd96/mender.git
dotnet pack mender/Mender.Hl7.sln -c Release -o ./packages
dotnet nuget add source "$(pwd)/packages" --name mender-local
dotnet add package Mender.Hl7.V2
dotnet add package Mender.Hl7.V2.Ack
```

Most applications need only a few packages:

| You want to | Add |
| --- | --- |
| Parse, read, edit and write messages | `Mender.Hl7.V2` |
| Build ACKs | `Mender.Hl7.V2.Ack` |
| Send or receive over MLLP | `Mender.Hl7.Transport.Mllp` |
| Run listeners in a .NET host with dependency injection | `Mender.Hl7.Hosting` |
| Use MLLP on a Kestrel endpoint next to HTTP | `Mender.Hl7.Transport.Mllp.Kestrel` |
| Exchange messages as files | `Mender.Hl7.Transport.File` |
| Change messages with JSON transforms | `Mender.Hl7.V2.Transform` |
| Make test data from live-shaped messages | `Mender.Hl7.V2.Anonymisation` |
| Write tests against messages | `Mender.Hl7.Testing` |

Every package supports Native AOT and trimming.

## 2. Parse a message

The parser never throws for bad data. It returns a result with diagnostics, and their messages are fixed text that never contains message content, so they are safe to log.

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

The default parser is lenient: it accepts `\n` line endings and junk before MSH, with a warning. See [Concepts](concepts.md#parse-modes) for the strict and repair modes.

## 3. Read and edit values

Paths look like the ones in the HL7 standard: `PID-5.1` is the first component of the fifth PID field. `Text` gives the unescaped value, `Raw` the bytes on the wire.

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

Edits escape the value for you and return an `EditResult`. A rejected edit leaves the message as it was. Everything you did not change is written out byte for byte.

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

HL7 tells "empty" (leave the receiver's value alone) apart from "null" (`""`, delete it). Mender keeps the two apart, and refuses a literal `""` in `Set` so you can't delete data downstream by accident:

<!-- recipe: states -->
```csharp
message.Set("PID-8", "F").EnsureSucceeded();       // Present: F
message.Clear("PID-13").EnsureSucceeded();         // Empty: nothing between the delimiters
message.SetNull("PID-14").EnsureSucceeded();       // Null: "" (delete the receiver's copy)

var state = message.Get("PID-14").State;           // Hl7ValueState.Null
var refused = message.Set("PID-15", "\"\"");       // literal "" is refused: use SetNull
```

## 4. Acknowledge it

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

The ACK uses the version, delimiters and control ID of the original message, even if a handler changed MSH-10 before acknowledging it.

## 5. Host a listener

With `Mender.Hl7.Hosting`, a listener is a few lines in `Program.cs`. The handler returns accept, error or reject, and the server sends the ACK:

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

Off loopback, the listener needs TLS unless you turn that off explicitly. `samples/MllpEcho` is a runnable listener, and `samples/KestrelMllp` serves MLLP and HTTP from one ASP.NET Core app.

## Next steps

- [Concepts](concepts.md) explains paths, value states, the change log and the PHI rules.
- The [cookbook](cookbook.md) has recipes for batches, segments, transforms, anonymisation, files and tests.
- The [diagnostics reference](diagnostics.md) lists every code a result can carry.
