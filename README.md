# Mender

An open-source HL7 v2 library for .NET 10. It parses, edits and writes HL7 v2 messages for every version from 2.1 to 2.9.1, and sends and receives them over MLLP.

Mender focuses on HL7 v2. FHIR, CDA and mapping are out of scope; for FHIR in .NET, use the Firely .NET SDK.

**Documentation:** start with [getting started](docs/getting-started.md), then the [cookbook](docs/cookbook.md), [concepts](docs/concepts.md), the [diagnostics reference](docs/diagnostics.md) and the [nHapi migration guide](docs/migrating-from-nhapi.md). The [docs index](docs/README.md) lists everything.

The design, the plan and the decision records are in [docs/design/system-design.md](docs/design/system-design.md). What is built so far is in [docs/implementation-status.md](docs/implementation-status.md).

## What's in this release (M1 runtime)

| Package | What it does |
| --- | --- |
| `Mender.Hl7.Abstractions` | `Result<T>`, diagnostics, PHI redaction, OpenTelemetry sources. No dependencies. |
| `Mender.Hl7.V2` | Version-neutral message model, ER7 parser and writer, escaping, paths, MSH-18 character sets, batch files, message editing, the message builder. |
| `Mender.Hl7.V2.Ack` | ACK generation, original and enhanced mode, version-correct MSA and ERR. |
| `Mender.Hl7.Transport.Mllp` | MLLP server and client over TCP, TLS and mutual TLS. |
| `Mender.Hl7.Transport.Mllp.Kestrel` | `listenOptions.UseHl7Mllp()`: MLLP on a Kestrel endpoint in an ASP.NET Core host, next to HTTP. (preview) |
| `Mender.Hl7.Hosting` | Dependency injection, hosted MLLP and file listeners, transforms as pipeline stages (`UseTransform`), named clients, health checks. |
| `Mender.Hl7.V2.Transform` | Declarative JSON transforms with conditions, value maps (in memory or CSV) and regex replacement, compiled once; atomic per message, with dry runs. (M2 core, preview) |
| `Mender.Hl7.V2.Anonymisation` | Test data from live-shaped messages: keyed, shape-keeping pseudonyms, per-patient date shifting, redaction, the `uk-test-data` profile and a leak check. (M2 core, preview) |
| `Mender.Hl7.Transport.File` | File-drop exchange: watched inbox, ACK files, archive and quarantine; atomic outbound writes. (M2 core, preview) |
| `Mender.Hl7.Testing` | Synthetic messages and round-trip assertions for your own tests. |
| `tools/Mender.Hl7.Analyzers` | `MENDER001` (message content logged) and `MENDER002` (EditResult ignored), shipped inside `Mender.Hl7.V2`. |

The M2 core is built: the transform engine, value maps, file transport, anonymisation and transforms as listener pipeline stages. Typed per-version models, validation and v2.xml are optional packages that the core never depends on; they need the HL7 v2 database, which the code generator imports.

## Requirements

- .NET 10 SDK (10.0.100 or later; `global.json` rolls forward to the latest 10.0 feature band).
- Any of these editors:
  - **Visual Studio 2022** 17.14 or later, or **Visual Studio 2026**: open `Mender.Hl7.sln`.
  - **VS Code**: open the folder and install the recommended extensions (C# Dev Kit). Build, test and launch tasks are in `.vscode/`.
  - **JetBrains Rider** 2025.3 or later: open `Mender.Hl7.sln`.
  - Any text editor plus the `dotnet` CLI.

## Build and test

```bash
dotnet restore
dotnet build
dotnet test
```

The scripts `build.sh` and `build.ps1` run the same steps as CI: a strict build (warnings as errors), the tests, and the Native AOT smoke test.

```bash
./build.sh            # Linux / macOS
pwsh ./build.ps1      # Windows
```

Warnings are errors on CI (`CI=true`) or with `-p:Hl7StrictBuild=true`. Local IDE builds keep them as warnings.

## Quick start

```csharp
using Mender.Hl7.V2;

var result = Hl7V2Parser.Default.Parse(er7Text);
if (!result.IsSuccess)
{
    // Data errors are diagnostics, not exceptions.
    foreach (var d in result.Diagnostics) Console.WriteLine(d);   // PHI-free
    return;
}

using var msg = result.Value;
var mrn = msg.Get("PID-3[1].1").Text;            // read
msg.Set("PID-5.1", "SMITH").EnsureSucceeded();    // replace a value (escaped for you)
msg.SetNull("PID-13");                            // HL7 null ("") — delete downstream
msg.Clear("PID-14");                              // empty — leave unchanged downstream
msg.RemoveSegments("ZPI");                        // structural edits
string output = msg.ToEr7String();                // untouched bytes are written unchanged
```

Hosting an MLLP listener:

```csharp
builder.Services
    .AddHl7V2()
    .AddHl7MllpServer("lab-in", o =>
    {
        o.BindAddress = "any";
        o.Port = 2575;
        o.ServerCertificate = certificate;   // TLS is required by default off loopback
    })
    .AddHandler<LabResultHandler>();
```

See `samples/MllpEcho` for a runnable listener and `samples/AotSmoke` for the Native AOT check.

## Repository layout

```text
src/          runtime packages
tests/        xUnit v3 test projects and tests/corpus (synthetic HL7 files, one per version)
tools/        analyzers (and, later, the hl7gen code generator)
benchmarks/   BenchmarkDotNet (performance targets NF-PERF-01, NF-EDIT-02, NF-EDIT-03)
fuzz/         SharpFuzz harnesses
samples/      MllpEcho, KestrelMllp, AotSmoke
docs/         user guides and cookbook, design document, decision records, implementation status
```

## Working rules

- **No real patient data**, anywhere: tests, samples, issues or logs. Use `Mender.Hl7.Testing.SyntheticMessages`.
- HL7 test files use a bare `\r` between segments. `.gitattributes` marks `*.hl7` as binary so Git never rewrites them. Don't open and re-save them in an editor that changes line endings.
- AI agents follow [CLAUDE.md](CLAUDE.md).

## Package versions

Package versions are in `Directory.Packages.props`. They were chosen without network access, so run `dotnet list package --outdated` after the first restore and update as needed.
