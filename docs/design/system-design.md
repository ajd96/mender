# Mender: HL7 v2 library for .NET: system design and architecture

11 December 2026

Mender is an open-source, modular family of NuGet packages on .NET 10 LTS for reading, changing and exchanging HL7 v2 messages, versions 2.1 to 2.9.1. FHIR and CDA are deferred (section 10). The first release puts the v2 parser, basic message editing and MLLP transport into production. This document is the design and plan for Claude agents to implement. For what has been built so far, see [implementation-status.md](../implementation-status.md).

## 1. Executive summary

The library is a clean-room family of NuGet packages targeting `net10.0` (LTS until 14 Nov 2028, C# 14). At its centre is a span-based HL7 v2 engine that works with any version. An editing layer changes messages without disturbing untouched bytes. Generated typed models for each version are optional packages on top (M2), and nothing in the core depends on them (ADR-021).

HL7 v2 goes first because it still carries most interface traffic. HL7 International reports that 95% of US healthcare organisations use v2, and NHS England pathology messaging still runs on it.

### Why build it

- **nHapi** (MPL-2.0): last release 3.2.4 in April 2025, with one maintainer.
- **HAPI v2** (Java): went five years without a release before 2023, and has no v2.9 models.
- **HL7-dotnetcore**: archived in July 2024.
- **Mirth Connect**: commercial from version 4.6 (March 2025).
- **Firely .NET SDK** (BSD-3-Clause, 6.10.0 on 8 Dec 2026) is healthy and covers FHIR well, which is why Mender leaves FHIR to it (ADR-020).

### Goals

1. Lossless parse and write for v2.1 to 2.9.1: an unedited message round-trips byte-identical.
2. Edit any part of a v2 message, with untouched content written out unchanged.
3. Bulk changes and anonymisation through declarative, reviewable transforms.
4. Native AOT and trimming compatible: no runtime reflection on hot paths and no `Reflection.Emit`.
5. Performance measured and gated in CI with BenchmarkDotNet.
6. Safe by default: logs that redact protected health information (PHI), TLS-first MLLP, bounded resources and fuzzed parsers.
7. Regenerable: all code derived from the specifications comes from one checked-in intermediate representation, the Spec IR.
8. Integrates with Microsoft.Extensions.\* (DI, Options, Logging, Hosting) and OpenTelemetry.

### Non-goals for 1.0

- A full interface engine with a routing GUI or persistence. The library is a toolkit for building one.
- FHIR, CDA, other HL7 v3 content, and v2-to-FHIR or CDA-to-FHIR mapping. These are deferred (section 10, ADR-020); use the Firely .NET SDK for FHIR.
- .NET Framework or netstandard2.0.
- Bundled SNOMED CT or LOINC content.
- RDF/Turtle parsing. Turtle writing is a stretch goal.

### Principles

1. **Generic first, typed second.** The generic message model is the source of truth. Typed models are views over it, so unknown and Z-segment content is never lost.
2. **Lenient in, strict out.** Accept non-conformant input and record diagnostics; always write conformant output.
3. **Spec as data.** Segment tables are generated, never hand-coded.
4. **No exceptions for data errors.** Return results with diagnostics. Exceptions are only for API misuse and unrecoverable transport faults.
5. **Edits never touch the original buffer.** Untouched bytes always survive.
6. **Clean-room.** Study other libraries but copy no code; nHapi and HAPI are MPL/GPL.
7. **Agent-friendly.** Small, test-first work packages that can be verified on their own.

### Release plan

| Release | Scope |
| --- | --- |
| M1 | v2 parser and writer for all 15 v2 versions, basic message editing by path, ACK generation, MLLP client and server, hosting |
| M2 core | Transforms, anonymisation, file transport |
| M2 optional | Spec metadata (IR) and code generation, typed models, typed setters, write policies, validation and conformance profiles, v2.xml. Separate packages; they ship when ready and never block the core |
| 1.0 | Hardening, threat model, API freeze, signed packages |
| Deferred | FHIR, CDA, v3 XML and mapping: see section 10 |

## 2. Requirements

Twenty functional requirements are spread across M1 and M2: eleven ship in M1, three in the M2 core and six in the optional typed-models track (ADR-021). FHIR, CDA and mapping requirements are deferred (section 10).

### Functional

| ID | Requirement | Release |
| --- | --- | --- |
| F-V2-01 | ER7 parsing for all v2 versions. Delimiters come from MSH-1 and MSH-2 (and FHS/BHS). Handles repetitions, components and sub-components. | M1 |
| F-V2-02 | Full escape handling: `\F\ \S\ \T\ \R\ \E\`, `\Xhh\`, `\H\ \N\`, `\.br\`, `\Cxxyy\` and `\Mxxyyzz\`, with `\Zxx\` passed through. | M1 |
| F-V2-06 | ACKs in original mode (AA/AE/AR) and enhanced mode (CA/CE/CR, MSH-15/16), with ERR segments shaped for each version. | M1 |
| F-V2-07 | Batch and file streaming (FHS/BHS/BTS/FTS) through `IAsyncEnumerable`. | M1 |
| F-V2-08 | MSH-18 character sets, with pluggable encodings. | M1 |
| F-V2-10 | Replace any value at field, repetition, component or sub-component level, addressed by path. Delimiters in new values are escaped by default. | M1 |
| F-V2-11 | Three distinct value states: present, empty (not sent, or "no change" in an update) and HL7 null (`""`, "delete this value"). Each can be read and written explicitly. | M1 |
| F-V2-12 | Add, insert, remove and move repetitions and segments, including Z-segments. | M1 |
| F-V2-13 | Clone, revert, change encoding characters and change declared version for a whole message. | M1 |
| F-V2-14 | Change log of every edit: path and kind of change, with no values by default. | M1 |
| F-TR-01 | MLLP client and server over TCP, TLS and mutual TLS. Release 1 framing, plus optional Release 2 commit ACKs. | M1 |
| F-V2-17 | Declarative transforms for bulk changes: set, copy, move, lookup-table mapping, regex replace, add or remove segments, conditions and loops. | M2 core |
| F-V2-18 | Anonymisation with deterministic pseudonyms, date shifting and free-text removal. | M2 core |
| F-TR-02 | File-drop exchange. | M2 core |
| F-V2-04 | Typed per-version segments, data types, groups, message structures, event-to-structure maps and tables. | M2 optional |
| F-V2-05 | Typed Z-segments and custom segments, through attributes (source generator) or runtime registration. Z-segments are always readable and editable by path in M1. | M2 optional |
| F-V2-03 | v2.xml encoding for 2.5 to 2.9, which have published XSDs; best effort for 2.3.1 and 2.4. | M2 optional |
| F-V2-09 | Validation: structure, cardinality, length, data type, tables and conformance profiles. | M2 optional |
| F-V2-15 | Typed setters on the per-version models and the version-neutral interfaces, writing to the same message. | M2 optional |
| F-V2-16 | Version-aware write policy: writes outside the version's definition can be allowed, warned about or rejected. | M2 optional |

### Non-functional

These are design targets, checked by benchmarks and tests in CI.

| ID | Target |
| --- | --- |
| NF-PERF-01 | Lazy ER7 parse of a \~2 KB ADT^A01: at most 2.5 µs on the reference host, with one allocation per segment plus a fixed handful per message ([ADR-023](../adr/0023-performance-targets-after-8-1.md); was 2 µs and 3 allocations). Full typed materialisation (optional typed models): at most 15 µs. |
| NF-PERF-02 | MLLP node: at least 20,000 small messages per second with ACK on 8 cores; p99 ACK latency under 5 ms at 5,000 messages per second. |
| NF-EDIT-01 | After any edit, untouched segments are written out byte-identical, and so are untouched fields inside edited segments. |
| NF-EDIT-02 | One `Set` on a parsed 2 KB message: first write to a field at most 1.5 µs and 2 KB; a later write to the same field at most 1 µs and 512 bytes ([ADR-023](../adr/0023-performance-targets-after-8-1.md); was 300 ns and 1 allocation). |
| NF-EDIT-03 | Serialising a 2 KB message carrying 10 edits: at most 5 µs. |
| NF-MEM-01 | Bounded buffers: 16 MiB maximum message size by default, configurable. Pooled buffers are returned on every path. |
| NF-THR-01 | Parsers and serializers are stateless and thread-safe. A message is edited by one thread at a time; `Freeze()` gives an immutable snapshot. |
| NF-AOT-01 | Every runtime package sets `IsAotCompatible=true` with zero trim and AOT warnings. No `Reflection.Emit`, `Expression.Compile` or runtime Roslyn scripting. |
| NF-COMPAT-01 | Semantic versioning, with the public API tracked by PublicApiAnalyzers and package validation. |
| NF-SEC-01 | No PHI in logs, traces, diagnostics, exception messages or the change log by default. |

## 3. Landscape and lessons learned

Every mature v2 library depends on the HL7 Access database and a code generator tied to one platform, and that is where they fail. This design instead invests in a portable, multi-source Spec IR, with typed views over one generic model. That avoids the 15 parallel class hierarchies of nHapi and HAPI.

| Library | Licence | Multi-version approach | Status (Dec 2026) | Lesson |
| --- | --- | --- | --- | --- |
| nHapi | MPL-2.0 | One model assembly per version, generated from the HL7 Access database | 3.2.4 (Apr 2025), released to fix a transitive vulnerability; one maintainer | Deep per-version hierarchies make cross-version code painful. Reflection lookup is not AOT-friendly. Code generation runs only on Windows. |
| HAPI v2 (Java) | MPL 1.1 / GPL | `hapi-structures-v21` to `v281`, generated from the HL7 database; no v2.9 | 2.6.0 (Feb 2025) added a connect timeout; the 2023 releases fixed an XML XXE weakness | HAPI retired its generator because it needed an old Windows VM for the Access driver. Own a portable IR. |
| HL7-dotnetcore / Efferent HL7-V2 | MIT | Generic only, not tied to a version, no validation | HL7-dotnetcore archived Jul 2024; HL7-V2 updated Oct 2026 | Simple generic APIs are popular. A breaking change to MSH indexing shows the convention must be fixed on day one. |
| Firely .NET SDK | BSD-3-Clause | One package per FHIR release over `Hl7.Fhir.Base` | 6.10.0 on 8 Dec 2026; Firely Server is commercial | Good reference design. Mender leaves FHIR to Firely (ADR-020). |
| Mirth / NextGen Connect | Proprietary from 4.6 | Channel engine built on HAPI | Commercial from Mar 2025; 4.5.2 was the last MPL release; forks exist (Open Integration Engine, BridgeLink) | Vendor licence risk is real, which is the core argument for owning the code. |
| python-hl7 / hl7apy | Various | hl7apy keeps per-version metadata dictionaries with validation levels | Community-maintained | Adopt "metadata as data, with validation levels". |

## 4. HL7 standards overview

The library supports all 15 HL7 v2 versions.

### HL7 v2.x

Supported versions: 2.1, 2.2, 2.3, 2.3.1, 2.4, 2.5, 2.5.1, 2.6, 2.7, 2.7.1, 2.8, 2.8.1, 2.8.2, 2.9 and 2.9.1. v2.9.1 is the current normative release (September 2024).

v2 is designed to be backward compatible: a 2.3 message is generally readable by a 2.6 system. The library leans on this with "parse as declared, view as any version".

**v2+** is HL7's FHIR-based, web-edited republication of v2 (CI build `hl7.v2plus`, informative status). It defines data types, segments and structures as StructureDefinitions. It is an input to the Spec IR, not a new wire version.

The table summarises differences that matter to the design. Years are approximate; agents take exact details from the IR.

| Version | Year | Design-relevant changes |
| --- | --- | --- |
| 2.9 / 2.9.1 | 2019 / 2024 | Clean-up; 2.9.1 is the current normative baseline |
| 2.8 to 2.8.2 | 2014 to 2015 | Incremental changes; schema errata for 2.6 to 2.8.2 published Oct 2019 |
| 2.7 / 2.7.1 | 2011 / 2012 | Deprecated types withdrawn; CWE gains a third tuple; conformance length; truncation character |
| 2.6 | 2007 | Start of the move from CE and TS to CWE/CNE and DTM |
| 2.5 / 2.5.1 | 2003 / 2007 | v2.xml schemas; 2.5.1 dominates in practice (about 93% of endpoints in one internet-wide scan) |
| 2.4 | 2000 | Conformance statements and query profiles |
| 2.3 / 2.3.1 | 1997 / 1999 | Large expansion; MSH-18 character set; structure ID in MSH-9.3 from 2.3.1; no official XSDs for 2.1 to 2.3 |
| 2.1 / 2.2 | 1990 / 1994 | Small segment set; no structure IDs; CM composite types common |

### Other HL7 standards (deferred)

CDA R2, other HL7 v3 content and FHIR are out of scope for 1.0 (section 10). In the UK, NHS England uses FHIR R4 for new APIs, and the Firely .NET SDK already covers FHIR for .NET.

### Feature compatibility

| Feature | v2.1–2.3 | v2.3.1–2.4 | v2.5–2.9.1 |
| --- | --- | --- | --- |
| Generic parse, read, edit and write | Yes | Yes | Yes |
| Typed models (optional, M2) | Yes | Yes | Yes |
| XML encoding (v2.xml) | No | Best effort | Yes |
| Profile validation | Basic | Yes | Yes |

## 5. High-level architecture

The library is four runtime layers over one dependency-free foundation, plus build-time tooling. Each layer depends only on the layers below it. All packages use the `Mender.Hl7` prefix.

```mermaid
flowchart TB
  subgraph T[Transport and hosting]
    Hosting:::m1 --- Mllp[Transport.Mllp]:::m1 --- File[Transport.File]
  end
  subgraph S[Semantics]
    Ack[V2.Ack]:::m1 --- Tr[V2.Transform] --- Anon[V2.Anonymisation]
  end
  subgraph M["Models (optional, M2)"]
    Common[V2.Model.Common] --- Vers[V2.Model.V21 … V291] --- Val[V2.Validation] --- V2X[V2.Xml]
  end
  subgraph C[Core]
    V2["V2: model, ER7, editing"]:::m1
  end
  subgraph F[Foundation]
    Abs[Abstractions]:::m1
  end
  T --> S --> C --> F
  M -.optional.-> C
  Tools["Tooling (build time): CodeGen CLI, SourceGenerators, Analyzers, Testing"] -.generates.-> M
  classDef m1 fill:#dbeafe,stroke:#2563eb
  style M stroke-dasharray: 5 5
```

The highlighted packages form the M1 spine: the v2 core with editing, ACKs, MLLP and hosting. Everything else adds to it without changing it. The models layer is optional: Transform, Anonymisation, transports and hosting never depend on it, so an application that works by path never installs it.

### Packages

| Package | Depends on | Contents | Release |
| --- | --- | --- | --- |
| `Mender.Hl7.Abstractions` | – | `Result<T>`, diagnostics, redaction, pooled buffers; no external dependencies | M1 |
| `Mender.Hl7.V2` | Abstractions | Generic message model, ER7 reader and writer, escaping, paths, character sets, editing layer | M1 |
| `Mender.Hl7.V2.Ack` | V2 | ACK factory | M1 |
| `Mender.Hl7.Transport.Mllp` | V2, Ack | MLLP client and server | M1 |
| `Mender.Hl7.Transport.Mllp.Kestrel` | Transport.Mllp, ASP.NET Core shared framework | `UseHl7Mllp()` on a Kestrel endpoint | Stretch (WP-8.5) |
| `Mender.Hl7.Hosting` | Transports, V2.Transform, Microsoft.Extensions.\* | DI, hosted MLLP and file listeners, transform pipeline stages, health checks | M1 |
| `Mender.Hl7.Testing` | – | Message builders, golden-file asserts, in-memory MLLP | M1 |
| `Mender.Hl7.V2.Transform` | V2 | Declarative transforms and bulk replacement; applies write policies when a spec metadata package is installed | M2 core |
| `Mender.Hl7.V2.Anonymisation` | V2.Transform | Pseudonymisation and test-data profiles | M2 core |
| `Mender.Hl7.Transport.File` | V2, Ack | File-drop exchange | M2 core |
| `Mender.Hl7.V2.Model.Common` | V2 | Version-neutral interfaces (`IMsh`, `IPid`, `IObx` and others) | M2 optional |
| `Mender.Hl7.V2.Model.V21` to `V291` (15) | V2, Common | Generated typed views, structure maps, tables, spec metadata | M2 optional |
| `Mender.Hl7.V2.Validation` | V2, Model.\* | Rules engine and conformance profiles | M2 optional |
| `Mender.Hl7.V2.Xml` | V2, Model.\* | v2.xml encoding | M2 optional |
| Tools: `Analyzers` | – | Build time only | M1 |
| Tools: `CodeGen` CLI, `SourceGenerators` | – | Build time only | M2 optional |

## 6. v2 core design

One generic, zero-copy message model serves every v2 version. Editing is a layer on top (section 7). Optional typed models (M2) are generated views over it.

### Generic message model

- `Hl7Message` owns a pooled, read-only buffer of the message as received.
- Parsing builds a compact index in pooled `int[]` arrays: segment offsets up front, then field, repetition, component and sub-component offsets on demand.
- Values are exposed as `ReadOnlySpan<char>`. Unescaping happens only when a value is read.
- **Indexing convention, fixed from day one:** MSH-1 is the field separator and MSH-2 the encoding characters. Paths are 1-based, e.g. `PID-3[2].1.2`, and group paths are supported, e.g. `PATIENT_RESULT[1]/ORDER_OBSERVATION[2]/OBX[1]-5`.
- `Freeze()` returns a thread-safe `IReadOnlyHl7Message`.

### Typed models and version abstraction (optional, M2)

These are separate packages. The core, ACKs, transports, hosting, transforms and anonymisation never reference them (ADR-021). Group paths and group-aware segment placement light up when they are installed.


- **Per-version views** are generated `readonly struct` wrappers over the generic model, such as `V251.Segments.Pid`. They hold no copy of the data.
- **Message structures** such as `V251.Messages.AdtA01` are generated navigators with cardinality metadata.
- **Version-neutral interfaces** in `Model.Common` are generated by aligning fields across versions with a lineage key from the IR (data element ID where available, otherwise position and name). `IPid` code runs unchanged on 2.3 to 2.9.1; a field missing in a version reports `FieldState.NotInVersion`.
- **Version resolution:** MSH-12 selects the model. The fallback policy is `Nearest`, `Specified` or `GenericOnly`. A 2.3 message can be read through 2.5.1 typing without converting it.
- **No reflection:** a generated `ModelRegistry` switches on version, structure and segment, using `static abstract` interface factories, so it is AOT-safe.

### Parser and serializer

- **Inputs:** `string` or `ReadOnlySpan<char>`, `ReadOnlySequence<byte>`, `Stream` and `PipeReader`. For bytes, an ASCII pre-scan of MSH finds MSH-18 before decoding.
- **Segment terminators:** `\r`, `\n` and `\r\n` are accepted in lenient mode; output always uses `\r`.
- **Modes:** `Strict` rejects structural errors. `Lenient` (the default) records a diagnostic and carries on: unknown segments go into an `Unexpected` slot and extra fields are kept. `Repair` also trims trailing delimiters and fixes line endings.
- **Group binding:** a generated state machine per message structure. Unknown and Z-segments attach to the nearest preceding group, as HAPI does.
- **Serializer:** writes to `IBufferWriter<char>` or `IBufferWriter<byte>`, with options for trailing-delimiter trimming, escaping and output encoding.
- **`ParserLimits`** caps bytes, segments, fields, repetitions and escape expansion, as a defence against denial of service.

### Encoding characters, escaping and data types

- `EncodingCharacters` is a record struct holding the field, component, repetition, escape and sub-component delimiters, plus the optional truncation character `#` from v2.7.
- Delimiter scans use `SearchValues<char>` and `IndexOfAny`, with a fast path for values containing no delimiters.
- `\Xhh\`, `\C\` and `\M\` escapes go through pluggable `ICharsetEscapeDecoder` implementations. Formatting escapes are kept as tokens, with text and HTML renderers.
- Primitive types (ST, TX, FT, ID, IS, NM, SI, DT, TM, DTM, TS, GTS, varies) have `TryParse` methods into .NET types that keep precision. `Hl7DateTime` keeps precision and offset; NM maps to `decimal`.
- Composite types are generated per version. CM types are resolved per field, and OBX-5 `varies` is resolved through OBX-2.

## 7. Message editing (M1)

The first release can replace, clear or null any value, and add, remove or move repetitions and segments. Every byte that was not edited is written out unchanged. Edits sit in an overlay on top of the parsed message; the original buffer is never modified.

```mermaid
flowchart LR
  Buffer["Original buffer<br/>read-only, pooled"] --> Index["Lazy index<br/>offsets on demand"] --> List["Segment list<br/>ordered handles"] -->|copied verbatim| Ser["Serializer<br/>writes ER7 out"]
  Api["Edit API<br/>Set, Clear, SetNull<br/>Insert, Remove, Move"] -->|structural edits| List
  Api --> Overlay["Field overlay<br/>edited fields only"]
  List -.on first write.- Overlay
  Overlay -->|re-encoded| Ser
```

Value edits go into the field overlay and structural edits into the segment list. The serializer copies everything else straight from the original buffer.

### Layers

1. **Original buffer.** The pooled bytes or chars as received. Read-only, and reference-counted so clones can share it.
2. **Lazy index.** Offsets for segments, fields, repetitions and components, built on demand (section 6).
3. **Segment list.** An ordered list of segment handles, each pointing at an original or a new segment. Inserting, removing or moving segments changes only this list.
4. **Field overlay.** The first write to a field turns that field, not the whole segment, into a small editable tree held in pooled buffers. Other fields in the segment keep pointing at the original bytes.
5. **Serializer.** Copies original bytes for untouched segments and fields, and re-encodes overlay fields with the message's delimiters.

### Value states

| State | On the wire | Meaning | Written with |
| --- | --- | --- | --- |
| Present | `SMITH` | A value | `Set(path, "SMITH")` |
| Empty | Nothing between delimiters | Not sent; in an update message, "leave unchanged" | `Clear(path)` |
| Null | `""` | Delete the receiver's stored value | `SetNull(path)` |

`Get` returns an `Hl7Value` with a `State` property, so callers never confuse empty with null. Passing the literal text `""` to `Set` is rejected by default (diagnostic `HL7V2-EDIT-0003`), so values can't be deleted downstream by accident.

### Paths

- `PID-5[2].1.1`: field 5, repetition 2, component 1, sub-component 1. All indexes are 1-based; no repetition index means the first.
- `OBX[3]-5`: field 5 of the third OBX segment.
- Group paths, e.g. `PATIENT_RESULT[1]/ORDER_OBSERVATION[2]/OBX[1]-5`.
- `[*]` means every repetition or occurrence (reads and transforms only); `[+]` appends a new repetition (writes only).

### Rules

- **Auto-expansion.** Writing past the current end pads with empty positions, e.g. writing `PID-3[4]` when two repetitions exist creates an empty third. On by default. Trailing empty positions created by edits are trimmed on output; those in untouched fields are kept as received.
- **MSH-1 and MSH-2** can't be set by path. `ChangeEncodingCharacters` replaces them and re-escapes every value on output.
- **MSH-12** changes through `ChangeVersion`, which re-binds typed views but does not convert content.
- **Stable handles.** Each segment has a handle that survives edits elsewhere, and typed models hold handles rather than positions. Using a removed segment's handle throws `Hl7StaleReferenceException`, as API misuse.
- **Re-binding.** After a structural edit, groups are re-bound the next time a group path or typed model is used. A message that no longer fits its structure gets a diagnostic, not a failed edit.
- **ACKs.** The ACK factory reads `OriginalHeader`, so a handler that edits MSH-3, MSH-4 or MSH-10 still ACKs the real sender with the original control ID.
- **Results.** Every edit returns an `EditResult`. A rejected edit leaves the message unchanged. Analyzer `MENDER002` warns when a result that could be a rejection is ignored.

### API

```csharp
public enum Hl7ValueState { Empty, Null, Present }

public readonly record struct EditResult(bool Succeeded, Hl7Diagnostic? Diagnostic);

public sealed partial class Hl7Message
{
    // Values
    public EditResult Set(Hl7Path path, ReadOnlySpan<char> value, EscapeMode mode = EscapeMode.Escape);
    public EditResult SetNull(Hl7Path path);           // writes ""
    public EditResult Clear(Hl7Path path);             // writes nothing
    public Hl7ValueState GetState(Hl7Path path);

    // Repetitions
    public int AppendRepetition(Hl7Path field);        // returns the new 1-based index
    public EditResult InsertRepetition(Hl7Path field, int index);
    public EditResult RemoveRepetition(Hl7Path field, int index);

    // Segments
    public IReadOnlyList<Hl7SegmentHandle> Segments { get; }
    public Hl7SegmentEditor AddSegment(string id);     // placed by group rules; appended if generic-only
    public Hl7SegmentEditor InsertSegmentAfter(Hl7SegmentHandle anchor, string id);
    public Hl7SegmentEditor InsertSegmentBefore(Hl7SegmentHandle anchor, string id);
    public EditResult MoveSegment(Hl7SegmentHandle segment, Hl7SegmentHandle after);
    public EditResult RemoveSegment(Hl7SegmentHandle segment);
    public int RemoveSegments(string id);              // e.g. every ZPI; returns the count

    // Whole message
    public Hl7Message Clone();
    public EditResult ChangeEncodingCharacters(EncodingCharacters delimiters);
    public EditResult ChangeVersion(Hl7Version version);
    public bool IsModified { get; }
    public IReadOnlyList<Hl7Change> Changes { get; }
    public void RevertAll();
    public Hl7EditCheckpoint CreateCheckpoint();       // used by transforms for atomic runs
    public void RestoreCheckpoint(Hl7EditCheckpoint checkpoint);
    public IReadOnlyHl7Message OriginalHeader { get; }
}

// New segment, fields set with paths relative to the segment
msg.InsertSegmentAfter(pid, "ZPI")
   .Set("1", "A")
   .Set("3.2", "LOCAL");

// New message
using var msg = Hl7MessageBuilder.Create(Hl7Version.V251, "ADT^A08^ADT_A01")
    .Set("MSH-3", "EPR")
    .Set("PID-3[1].1", "123456")
    .Build();
```

### Threads, memory and the change log

- `Hl7Message` is edited by one thread at a time. `Freeze()` returns a read-only snapshot, so editing it fails at compile time. Freezing bakes in the overlay, at a cost that grows only with the edited fields.
- `Clone()` shares the read-only original buffer and copies the overlay, so clones never affect each other.
- Overlay buffers come from pools and are returned on `Dispose`.
- Every edit adds an `Hl7Change`: path, kind of change (set, clear, null, insert, remove or move) and the transform step, if any. It holds no values unless `ChangeLogOptions.CaptureValues` is on, and then values pass through `IPhiRedactor`. The log serialises to JSON for audit trails.

## 8. Advanced editing (M2)

M2 builds on the M1 editing layer. Transforms and anonymisation are the M2 core and work by path. Typed setters and write policies belong to the optional typed-models track (ADR-021).

### Typed setters (M2 optional)

Generated models get setters and `Add()` methods that write to the same message, so typed and path edits always agree.

```csharp
var adt = msg.As<V251.Messages.AdtA01>();
adt.Pid.PatientName[0].FamilyName.Surname = "SMITH";        // PID-5.1.1
adt.Pid.DateTimeOfBirth.Time = new Hl7DateTime(1980, 5, 1); // precision kept: day
var cx = adt.Pid.PatientIdentifierList.Add();               // new repetition
cx.IdNumber = "123456";
adt.Pid.PatientAlias.SetNull();                              // ""
var obx = adt.AddObservation();                              // placed at the right group position

IPid pid = msg.Segment<IPid>();                              // version-neutral, 2.3 to 2.9.1
pid.PatientIdentifiers[0].Id = "123456";
```

### Write policies (M2 optional)

When a spec metadata package is installed, every write is checked against the version's metadata from the Spec IR. `EditPolicy` decides whether a problem is allowed, warned about or rejected. Policies are set per message, per transform, or as a default through `IOptions<Hl7EditOptions>`. Each check has a stable `HL7V2-EDIT-nnnn` code, so failures map to ERR segments like validation failures.

| Check | Options | Lenient (default) | Strict |
| --- | --- | --- | --- |
| Field position beyond the version's definition | Allow, Warn, Reject | Warn | Reject |
| Value longer than maximum or conformance length | Allow, Warn, Truncate, Reject | Warn | Reject |
| Value doesn't match its data type | Allow, Warn, Reject | Warn | Reject |
| Coded value not in the HL7 or user table | Allow, Warn, Reject | Allow | Warn |
| Field withdrawn or backward-compatible only | Allow, Warn | Allow | Warn |
| Literal `""` passed to `Set` | Reject, TreatAsNull | Reject | Reject |
| Write past the current end | On, Off | On | On |
| Structural edit that breaks the message structure | Warn, Reject | Warn | Reject |

Without a spec metadata package, edits use the lenient values for the checks that need no IR metadata (the `""` and write-past-end rows). Truncate adds the truncation character where MSH-2 defines one (v2.7 and later) and cuts the value otherwise.

### Transforms (M2 core)

`Mender.Hl7.V2.Transform` runs declarative rules that change many values at once. Rules are JSON (comments and trailing commas allowed), validated against `schema/transform.schema.json` and compiled once into an AOT-safe plan. YAML would need a new package and an ADR, so it is not supported yet. The example below is shown in YAML for readability; [transforms/samples/lab-in-normalise.json](../../transforms/samples/lab-in-normalise.json) is a working JSON transform.

```yaml
transform: lab-in-normalise
appliesTo: { versions: ["2.3", "2.4", "2.5.1"], messageTypes: ["ORU^R01"] }
policy: lenient
steps:
  - set:     { path: "MSH-5", value: "EPR" }
  - map:     { path: "PID-3[*].4.1", table: facility-codes, onMissing: keep }
  - copy:    { from: "PID-3[1].1", to: "PID-2.1", when: "not exists PID-2.1" }
  - replace: { path: "OBX[*]-5", pattern: "\\s+$", with: "", when: "OBX-2 == 'ST'" }
  - null:    { path: "PID-13", when: "PID-13 == 'UNKNOWN'" }
  - remove:  { segment: "ZPI" }
  - custom:  { name: "local-id-check" }
```

| Step | Does |
| --- | --- |
| `set`, `clear`, `null` | Write a value, empty a position or write HL7 null |
| `copy`, `move` | Copy or move a value between paths |
| `map` | Replace a value through a lookup table: in-memory or CSV (reloaded on change) |
| `replace` | Regex replace within a value |
| `add`, `remove`, `moveSegment` | Structural edits |
| `forEach` | Run nested steps over each match of a `[*]` path |
| `custom` | Run a C# `ITransformStep` registered by name in DI |

Conditions use a small predicate language. Inside a `[*]` loop, unindexed paths refer to the current occurrence.

```text
expr  := and ('or' and)*
and   := unary ('and' unary)*
unary := 'not' unary | 'exists' path | '(' expr ')' | cmp
cmp   := path ('==' | '!=' | 'startsWith' | 'matches') literal
       | path 'in' '[' literal (',' literal)* ']'
```

- A transform is atomic per message: if a step is rejected, the message reverts to its state before the transform. The engine uses `Hl7Message.CreateCheckpoint()` and `RestoreCheckpoint()`, which restore values, segments, delimiters, the change log and diagnostics.
- `[*]` in a step's path runs the step once per match, and its `when` sees the current match. `forEach` takes `segment` (`"OBX"`) or a field path with `[*]` (`"PID-3[*]"`). Outside a loop, an unindexed segment in `remove` and `moveSegment` means every occurrence; elsewhere it means the first.
- `exists` is true for a present value or HL7 null. Comparisons use the unescaped text; with a `[*]` path they are true when any value matches, and `!=` is the negation of `==`.
- With `policy: strict`, a step that finds nothing to change rejects the transform and auto-expansion is off for the run; `lenient` (the default) skips such steps.
- Changes are logged with the step's `name`, or `<transform>/steps[n].<kind>` when it has none. Diagnostics use the same location and never contain values.
- `map` looks up each value's plain text in a named `IValueMap` and writes the result escaped. `onMissing` is `keep` (the default), `clear`, `null`, `default` (with `default: "..."`) or `reject`, which rolls the transform back with `HL7V2-XFRM-0108`. Tables are registered with the compiler (normally from DI), never loaded by the transform file: `InMemoryValueMap`, or `CsvValueMap`, which reloads a changed file on lookup at most every `ReloadCheckInterval` and keeps the previous table if the new file is invalid. Replace CSV files atomically (write a new file, then rename it over the old one); on Windows, retry the rename if it is denied while a reload is reading the file.
- `replace` runs a .NET regular expression over each value's plain text (`$1` and `${name}` in `with`) and writes the result escaped; an empty result clears the value. Patterns use `RegexOptions.NonBacktracking` with the compiler's `RegexTimeout`, so lookarounds and backreferences are rejected at compile time, and a timeout rolls the transform back with `HL7V2-XFRM-0105`.
- `map` and `replace` skip empty and HL7-null values, and an unchanged result is not written, so it adds nothing to the change log.
- Regex steps use `RegexOptions.NonBacktracking` with a timeout, and each transform has a per-message budget for steps and time.
- A dry run returns a change report (paths and kinds, no values) without modifying the message.
- Transforms plug into the pipeline with `.UseTransform("lab-in-normalise")` on an MLLP or file listener, run before sending outbound, or are called directly with `ITransform.Apply(message)`.
- Transform files load only from trusted locations, with a size limit. Custom steps come only from DI-registered types.

### Anonymisation (M2 core)

`Mender.Hl7.V2.Anonymisation` turns live-shaped messages into test data with repeatable pseudonyms. It is a separate package because it handles secret keys.

| Action | Effect |
| --- | --- |
| `pseudonymise` | Keyed HMAC-SHA256, formatted to keep the value's shape. The same input and key always give the same output, so records still link. |
| `shiftDate` | Moves dates by a per-patient offset, keeping precision and intervals |
| `generalise` | Reduces detail, e.g. date of birth to year, postcode to outward code |
| `redact` | Replaces the value with fixed text |
| `drop` | Clears the value or removes the segment |

- **Built-in `uk-test-data` profile:** pseudonymise PID identifiers (PID-2, 3, 4, 19, 20); redact names (PID-5, 6, 9); shift PID-7; generalise the PID-11 postcode and redact the rest; drop phone numbers. Redact NK1, GT1, IN1 and IN2 personal data. Drop NTE-3 and free-text OBX-5 (TX, FT). Drop Z-segments unless allow-listed. PV1 staff pseudonyms are optional.
- **NHS numbers:** a pseudonym with a valid Modulus 11 check digit could match a real person. NHS-number-shaped pseudonyms come only from a configured non-issuable range, confirmed by information governance. With no range configured, pseudonyms get an invalid check digit.
- **Keys** come from configuration secrets, never transform files.
- **Output:** a report of fields changed with counts, no values, plus an optional leak check that fails any message still containing an original identifier, name, postcode or birth date.
- Anonymisation reduces risk but does not guarantee anonymity. Output needs information governance sign-off before it leaves a controlled environment.

Implementation notes (WP-4.8):

- `Anonymiser(profile, options).Anonymise(message)` changes the message in place and returns a report: values changed per rule, segments removed, leaks (field and category) and diagnostics, never values. A failed run (a leak or a failed edit) returns the message to its state before the call, through an edit checkpoint.
- Rules take segment paths. A path without a segment index applies to every occurrence, and without a repetition to every repetition. `pseudonymise` and `redact` change every non-empty leaf (component and subcomponent) under the path; date rules take component 1 only, so a TS field's degree-of-precision component stays. `drop` of a whole field removes every repetition. `When("2", "TX", "FT")` limits a rule to segments whose field holds one of the values.
- Pseudonyms: HMAC-SHA256 over a domain label and the value, extended with a counter. Digits stay digits and letters keep their case; other characters are kept. Any ten-digit result is NHS-number-shaped: it comes from `NhsNumberRange` with a valid Modulus 11 check digit when one is configured, and otherwise gets an invalid check digit.
- Date offset: HMAC of the first `PID-3.1` (read before any rule runs), nonzero, within `MaxDateShiftDays` (default 365). All dates of one patient move together, so intervals hold. Only the date part changes: time, fraction and offset text stay as written. A value that is not a date is cleared with a warning; with no patient identifier the key's fallback offset is used with a warning.
- Leak check: originals are collected as rules run. Identifiers and names are matched word by word (words of three or more characters), postcodes with spaces removed, and birth dates as the start of any date. Street and town words are redacted but not checked, because they match unrelated text.
- The change log records paths only during a run, whatever the message's `ChangeLogOptions` say. The message still holds the originals in memory (ADR-014), so callers serialise the output and release the message.
- `AnonymisationStep` runs an anonymiser as a transform `custom` step; a leak rejects the transform.
- Diagnostic codes: `HL7V2-ANON-0001` leak detected, `0002` invalid date, `0003` no patient identifier, `0004` invalid postcode, `0005` edit failed.
- `uk-test-data` additionally pseudonymises PID-18 (account), PID-21 (mother's identifier) and MRG-1 to MRG-4 (so merges still link), drops PID-40, and shifts the admission and discharge dates (PV1-44, PV1-45) with the patient's other dates.

## 9. Validation, ACKs and MLLP transport

ACK generation and MLLP ship in M1; the validation engine is part of the optional M2 typed-models track.

### Validation engine (M2 optional)

Rules implement `IValidationRule<TContext>` and run in this order:

1. Structure, using the generated state machine.
2. Usage and cardinality (R, RE, O, C, X, B, W).
3. Length, including conformance length from v2.7.
4. Data type format.
5. Tables.
6. Conformance profiles.
7. Custom rules.

- **Profiles** come from HL7 v2 XML message profiles (the format HAPI's `confgen` reads), v2+-style constraints, or an internal JSON or YAML format. All are compiled into AOT-safe rule tables.
- **Output** is a `ValidationReport`: path, severity, HL7 table 0357 error code and rule ID, convertible to ERR segments.
- **Tables** come from the terminology.hl7.org (THO) v2 CodeSystems, which are public-domain licensed. User-defined tables come from configuration.

### ACK generation (M1)

`IAckFactory.Create(request, outcome, options)`:

- swaps the sending and receiving application and facility;
- copies MSH-10 into MSA-2;
- sets MSH-9 to `ACK^{event}^ACK` where the version supports it;
- honours MSH-15 and MSH-16 (AL, NE, ER, SU);
- reads the original header, so edits to MSH never misdirect an ACK.

Enhanced mode separates the commit ACK (CA) from the application ACK. The transport can send the commit ACK automatically on durable receipt, or leave it to the handler. An optional `IMessageIdStore` detects duplicates by MSH-10 and sender.

### MLLP client and server (M1)

**Framing.** Each frame is `0x0B`, the payload, then `0x1C 0x0D`. As MLLP Release 2 requires, the receiver discards bytes before the start block. Release 2 commit ACK and NAK are optional per endpoint. The framer uses `SequenceReader<byte>` and never holds a `ReadOnlySequence` after `AdvanceTo`, because the buffer is only valid until then.

**Inbound flow.**

1. The sender's bytes arrive over TCP, optionally through TLS.
2. The framer extracts a complete frame from the pipe.
3. The ER7 parser turns it into an `Hl7Message` with diagnostics.
4. Optional transforms run (M2).
5. The handler returns accept, error or reject.
6. The ACK factory builds the ACK, which goes back framed on the same connection.

**Server.**

- Pipeline: `Socket`, then optional `SslStream` (TLS 1.2 or 1.3, mutual TLS validation callback), then `PipeReader` and `PipeWriter`, then a bounded `Channel<T>`, then handlers.
- Messages on one connection are handled in order by default.
- Backpressure through pipe pause thresholds.
- Configurable idle and frame timeouts, maximum frame size, connection limits, and IP or certificate allow-lists.

**Client.**

- Pooled persistent connections, with ACK correlation on MSH-10.
- Jittered retry, circuit breaker and connect timeout. HAPI only added a connect timeout in 2.6.0.

**Kestrel adapter.** `Mender.Hl7.Transport.Mllp.Kestrel` adds `listenOptions.UseHl7Mllp(handler?, configure?)`, so an ASP.NET Core host can run MLLP on a Kestrel endpoint next to HTTP. Kestrel owns the socket: TLS comes from `UseHttps` (called first), and connection limits from Kestrel. Each connection runs the same `MllpConnectionProcessor` as `MllpServer`, so framing, ACKs, timeouts, logs and telemetry match. Plain TCP on a non-loopback endpoint is refused unless `AllowInsecureTransport` is set. The handler, parser, ACK factory and logger come from the application's services when not passed. `samples/KestrelMllp` shows a host.

### File transport (M2 core)

`Mender.Hl7.Transport.File` exchanges messages through directories.

- **Inbound.** `FileListener` watches an inbox with a file system watcher and a polling fallback. A file is read once its size and write time have been stable for `StableFor`; hidden, `.tmp`, `.part` and `.filepart` files are skipped. Each file may hold one message, several messages or an FHS/BHS batch, streamed through the batch reader, so memory is bounded by the largest message.
- Each message goes to the same `IHl7MessageHandler` as MLLP. `ConnectionId` is a short file ID; file names are never logged, because senders choose them and they can hold identifiers.
- **ACKs.** With `AckDirectory` set, the ACKs for a file are written together to `<name>.ack.hl7`, honouring MSH-15 and MSH-16.
- **Outcome.** When every message is accepted the file is archived (name collisions get a timestamp) or deleted. Otherwise the whole file moves to the error directory with `<name>.errors.txt`, which lists each problem by message number and code (`HL7-FILE-nnnn` or the parse code), never values. Accepted messages in a failed file are not undone; the ACK file shows each outcome.
- A file that cannot be read or moved stays in the inbox and is retried on the next scan.
- **Outbound.** `FileMessageWriter` writes each file under a hidden temporary name and renames it when complete, so receivers never see a partial file.
- **Hosting.** `AddHl7FileListener("files-in", o => ...)` runs a listener as a hosted service, with the same `AddHandler` and `UseTransform` builder as MLLP listeners. The health check reports a file listener that stopped unexpectedly; its log line names the exception type only, because I/O messages can carry file names.

### Transforms as pipeline stages (WP-3.6)

- `TransformingMessageHandler` (in `V2.Transform`) wraps any `IHl7MessageHandler`: it runs transforms in order on each inbound message, then calls the handler. A transform that does not apply is skipped.
- A rejected transform leaves the message unchanged, skips the handler and is acknowledged AR with fixed text and error code 207. `TransformStageOptions` can choose AE (to invite a retry), the text and the code.
- ACKs are built from `OriginalHeader`, so they reach the original sender even when a transform rewrites MSH-3, MSH-4 or MSH-10.
- In hosting, `services.AddHl7Transform(name, factory)` or `AddHl7TransformFile(name, path)` registers a transform by name, and `.UseTransform(name)` adds it to an MLLP or file listener; `.WithTransformStageOptions(...)` sets the rejection ACK. Transform files compile once at start-up with a `TransformCompiler` from `AddHl7TransformCompiler(options)`, which picks up `ITransformStep` and `IValueMap` services. An unknown transform name, an untrusted path or a file that fails to compile stops start-up with the name and diagnostic codes.
- Outbound, call `ITransform.Apply` before sending with `IMllpClient` or `FileMessageWriter`.

## 10. Deferred: FHIR, CDA and mapping

FHIR, CDA, other HL7 v3 content and v2-to-FHIR mapping are out of scope for 1.0 (ADR-020). Mender's purpose is reading, changing and exchanging HL7 v2 messages, and these areas were the largest and riskiest part of the original plan.

- **FHIR:** use the Firely .NET SDK (BSD-3-Clause). A Mender handler can convert a v2 message to Firely resources in application code.
- **CDA and v3:** no support. Process CDA documents as XML with `System.Xml` if needed.
- **Mapping:** no built-in v2-to-FHIR engine. The HL7 V2-to-FHIR Implementation Guide and Microsoft's FHIR-Converter remain options for applications that need it.

**Reopening this decision.** The original designs (FHIR models generated from the FHIR NPM packages, FHIRPath, validation with the HL7 Java validator as oracle, CDA models from the CDA R2 schemas, and a ConceptMap-driven mapping engine) are kept in [archive/system-design-with-fhir-and-cda.md](archive/system-design-with-fhir-and-cda.md). To reopen any of them, write a new ADR that supersedes ADR-020, add the work packages back to section 17, and keep each area in its own packages so the v2 core never depends on them.

## 11. Extensibility, errors, configuration and observability

Extension points are interfaces registered in DI, errors are stable diagnostic codes, and telemetry never carries PHI.

### Extension points

- **Z-segments and custom segments:** `[Hl7Segment("ZPI", Version = "2.5.1")]` on a partial class. An incremental source generator emits the accessors and the registry entry. `ISegmentRegistry` handles definitions supplied at runtime.
- **Plug-in interfaces:** `IValidationRule`, `ITransformStep`, `ICharsetEscapeDecoder`, `IHl7MessageHandler`, `IMessageIdStore` and `ITransportInterceptor`.

### Errors

- `Hl7Diagnostic(code, severity, location, template, args)` with stable codes such as `HL7V2-PARSE-0001` and `HL7V2-EDIT-0003`.
- Message templates never include field values. Values sit in a property bag that respects redaction.
- Exceptions are used only for API misuse (such as stale segment handles) and unrecoverable transport faults.

### Configuration

All options use `IOptions<T>` with `ValidateOnStart`.

### Observability

- Logging uses source-generated `LoggerMessage`.
- `ActivitySource("Mender.Hl7")` emits spans: `hl7.mllp.receive`, `hl7.parse`, `hl7.validate` and `hl7.transform`.
- `Meter("Mender.Hl7")` emits metrics: message counts, ACK codes, parse errors, edit counts by kind (`hl7.edit.changes`), and latency histograms including `hl7.transform.duration`.
- Tags never contain values, or paths that include values.

## 12. Code generation pipeline

The pipeline serves only the optional typed-models track (ADR-021). M1 and the M2 core don't use it.

All spec-derived code is generated offline from one checked-in Spec IR by the `hl7gen` CLI, and the generated code is committed. No single free source is complete for v2, so the IR merges four.

### Inputs and licensing

| Input | Covers | Use | Licensing note |
| --- | --- | --- | --- |
| HL7 v2 Access database | v2.1 to 2.9.1: events, structures, segments, fields, types, tables | Primary v2 source, as used by nHapi and HAPI | Sold by HL7 International; purchasers may use it in products. Buy the all-versions package and export once with a portable tool such as `mdbtools`. Commit only the normalised IR, after legal review. |
| v2.xml XSDs | 2.5 to 2.9, with 2019 errata for 2.6 to 2.8.2 | XML encoding and cross-checks | Not normative; none for 2.1 to 2.3; the v2.5 `fields.xsd` is not well-formed |
| v2+ StructureDefinitions | Centred on v2.9 | Descriptions and checks | Informative CI build |
| THO v2 tables | One CodeSystem per table, with "version introduced" | Table content | Public-domain licence |

HL7 standards are licensed free of charge, but HL7 keeps the copyright, and non-members may implement the material but not directly incorporate it. Generated code that embeds long definition text needs review. Either hold an organisational membership or strip descriptive text and keep only codes, names and structure.

### Generator design

- **Commands:** `import-v2db`, `import-xsd`, `import-v2plus`, `import-tho`, `build-ir`, `diff-ir`, `gen-v2`.
- **IR shape:** `Version → {DataTypes, Segments (Fields: seq, name, type, usage, rep, len, confLen, table), Groups, MessageStructures (state machine), Events, Tables}`. Every item records its source and a lineage key.
- **IR files (WP-2.1):** one JSON file per version, `spec-ir/<version>.json`, described by `spec-ir/schema/spec-ir.schema.json` (`schemaVersion` 1). `hl7gen` writes them in canonical order (items by id, fields by sequence, `\n` line ends), so unchanged sources regenerate identical files. Groups are nested elements of a message structure; the emitter builds the state machine from them. `hl7gen validate-ir` checks identifiers, duplicates, sequences, references between items, repetitions, lengths and sources, and reports `HL7GEN-IR-nnnn` diagnostics with locations such as `segments[PID].fields[3]`.
- **Source files:** only public-domain sources (THO) are committed, in `spec-sources/` with SHA-256 checksums. HL7-licensed files (v2.xml XSDs, v2+) are git-ignored and kept on the machine that runs the importer (decision of 2026-12-13).
- **THO import (WP-2.4):** `hl7gen import-tho <tho-folder> <output-folder>` writes a tables-only IR file per version (`HL7GEN-THO-nnnn` diagnostics). THO gives the version a table was introduced in and, for some values, the version they were deprecated in; it does not say when a value was added, so the reconciler (WP-2.5) corrects value history from the database.
- **v2+ import (WP-2.4):** `hl7gen import-v2plus <folder> <file> [--version 2.9]` reads segments and data types only (`HL7GEN-V2P-nnnn` diagnostics). Message structures and events wait for a later v2+ build. A field or component with usage W may have no data type, and `Varies` is a valid data type code (IR schema 1).
- **Emitters** use Scriban or `StringBuilder`. Output is deterministic: stable ordering, no timestamps, and an IR hash in the auto-generated header. Setters and `Add()` methods are emitted from M2 (section 8).

### Why offline generation

- The volume would slow IDE builds as a Roslyn incremental generator: 15 v2 versions, each with hundreds of segments, data types and message structures.
- Checked-in output can be reviewed and diffed.
- It survives toolchain decay, which is what broke HAPI's generator.
- T4 is rejected as legacy and Visual Studio-centric.

Incremental generators are used only for consumer-side code: Z-segments, profile views, `LoggerMessage` and System.Text.Json contexts.

### Adding a new version

1. Add the source files with checksums.
2. Run `build-ir`.
3. Run `diff-ir --from 2.9.1 --to <new>` for a change report.
4. Run `gen-v2 --version <new>`; the project is created from a template and `Model.Common` lineage is updated.
5. Run CI: golden corpus, API compatibility and benchmarks.
6. Open a pull request with the diff report.

## 13. Public API sketches

The signatures below are illustrative; final names are settled in the API review at the end of each phase. The editing API is in section 7.

```csharp
public interface IHl7V2Parser
{
    Result<Hl7Message> Parse(ReadOnlySpan<char> er7, Hl7ParseOptions? options = null);
    Result<Hl7Message> Parse(ReadOnlySequence<byte> bytes, Hl7ParseOptions? options = null);
    IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(PipeReader reader, Hl7ParseOptions? options = null, CancellationToken ct = default);
}

public sealed partial class Hl7Message : IReadOnlyHl7Message, IDisposable
{
    public Hl7Version Version { get; }
    public EncodingCharacters Delimiters { get; }
    public Hl7Value Get(Hl7Path path);                                     // "PID-3[1].1"
    public TModel As<TModel>() where TModel : IHl7MessageModel<TModel>;   // static abstract factory
    public IReadOnlyHl7Message Freeze();
}

// Optional Model package (M2); the core only defines IHl7MessageModel<T>
public readonly partial struct OruR01 : IHl7MessageModel<OruR01>
{
    public Msh Msh { get; }
    public GroupList<OruR01PatientResult> PatientResult { get; }
}

public interface IAckFactory
{
    Hl7Message Create(IReadOnlyHl7Message request, AckOutcome outcome, AckOptions? options = null);
}

public interface IHl7MessageHandler
{
    ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken ct);
}

public interface IMllpClient : IAsyncDisposable
{
    ValueTask<Result<Hl7Message>> SendAndReceiveAckAsync(IReadOnlyHl7Message message, CancellationToken ct = default);
}

// Hosting
services.AddHl7V2(o => o.Mode = ParseMode.Lenient)
        .AddHl7MllpServer("lab-in", o =>
        {
            o.Port = 2575;
            o.Tls = TlsMode.Required;
            o.MaxFrameBytes = 16 << 20;
        })
        .AddHandler<LabResultHandler>();
```

**Example: a lab feed handler.** It reads values by path, such as `ctx.Message.Get("OBX[1]-5")`, normalises or transforms them, forwards the message with an `IMllpClient`, and returns `HandlerResult.Accept()`. The server then sends AA or CA.

## 14. Cross-cutting concerns

Health data is special-category data, so security and PHI handling are defaults, not options.

### Security and PHI

- **Redaction.** `ToString()` returns only a structural summary, e.g. `ADT^A01 v2.5.1 [12 segments]`. An `IPhiRedactor` built on Microsoft.Extensions.Compliance.Redaction masks PID, NK1, IN1 and GT1 content. Analyzer `MENDER001` flags logging of raw messages.
- **Transport.** MLLP has no encryption of its own. TLS is required by default outside localhost, mutual TLS is supported, and certificate revocation checks are configurable.
- **XML.** v2.xml readers use `DtdProcessing.Prohibit`, `XmlResolver = null` and size limits. HAPI's XXE fix shows this risk is real.
- **Denial of service.** Caps on frame size, segments, repetitions and escape expansion; connection limits; timeouts; bounded channels; per-message transform budgets.
- **Configuration as code.** Transform and anonymisation files load only from trusted locations and are schema-validated.
- **Supply chain.** Central Package Management, lock files, signed packages, a CycloneDX SBOM and vulnerability scans in CI. Dependencies are kept to a minimum; nHapi needed a release just to fix a transitive vulnerability.

### UK compliance

- Health data is special-category data under UK GDPR and the Data Protection Act 2018. The NHS Data Security and Protection Toolkit (DSPT) is the annual assurance.
- The DCB0129 and DCB0160 clinical safety standards apply, so the project ships a hazard log template.
- The Data (Use and Access) Act 2025 extends powers to require IT standards from suppliers.
- HIPAA applies only if US data is involved.

### Performance and concurrency

- Hot paths use `SearchValues`, `ArrayPool` and `MemoryPool`, and bounded `stackalloc`; no LINQ.
- CI fails on a benchmark regression of more than 10%.
- Services are stateless singletons. Messages are owned by one handler and disposed after the ACK. `Freeze()` and `Clone()` handle fan-out. `ConfigureAwait(false)` throughout, and cancellation is honoured everywhere.

### Character sets

- MSH-18 values map through `CodePagesEncodingProvider`, which the host must register.
- An unknown character set raises a diagnostic and falls back to UTF-8.
- UK helpers: an NHS number Modulus 11 validator, and SNOMED CT as the primary coding system in UK profiles.

### Native AOT

- No `Type.GetType(string)` and no reflection-based serialization; System.Text.Json uses generated converters in a `JsonSerializerContext`.
- Transforms run as an interpreter when `RuntimeFeature.IsDynamicCodeSupported` is false.
- `samples/AotSmoke` is published with `PublishAot=true` and warnings as errors on every CI run.

## 15. Testing, quality, CI/CD and release

Every layer is tested against synthetic data only, with reference implementations as oracles. The core property for editing: after any random sequence of edits, edited paths read back their new values and untouched segments are byte-identical.

### Test suites

| Suite | Approach |
| --- | --- |
| Unit | xUnit v3; at least 90% line coverage on core parsers |
| Golden files | Synthetic corpus per version and event; expected model JSON and re-serialised ER7 as golden files (`Hl7Assert.MatchesGoldenFile`, ADR-022) |
| Round-trip | ER7 byte-identical; ER7 and v2.xml semantically equal |
| Property-based | CsCheck or FsCheck over random delimiters, escapes, repetitions and character sets; `parse(serialize(x)) == x`; no crashes |
| Edit properties | Random edit sequences with values containing delimiters, escapes and non-ASCII text; NF-EDIT-01 holds |
| Edit golden files | Set, clear, null, insert and remove results for v2.1, 2.3, 2.5.1 and 2.9.1 |
| Null and empty | `""` written only by `SetNull`; `Set` with `""` rejected; parsing `""` gives the Null state |
| Typed and path equivalence | Typed writes and matching path writes give identical bytes; tests generated with the models (M2 optional) |
| Structural edits | Group binding stays valid or raises the defined diagnostic; stale handles throw; clones stay isolated |
| ACK after edit | A message edited in a handler or transform is ACKed to its original sender with its original MSH-10 |
| Policy matrix | Every write-policy check under each option (M2 optional) |
| Transforms | Schema tests, regex timeouts, rollback on rejection, golden dry-run reports (M2) |
| Anonymisation | Leak test over the full synthetic corpus; pseudonyms stable per key; NHS-number-shaped output stays in range (M2) |
| Fuzzing | SharpFuzz with libFuzzer or AFL++ on the ER7 parser, escaping, paths, MLLP framer, v2.xml, transform files and predicates; nightly; crashes become regression tests |
| Differential | Corpus through HAPI v2 in a Java container for binding, values and validation verdicts |
| Transport | In-memory pipes and real sockets; TLS with a test CA; chaos tests for partial frames, slow senders, bytes before the start block and half-open connections |
| Architecture | `ArchitectureTests` fail if any core project reaches a `Model.*`, Validation or Xml package, directly or transitively (ADR-021) |
| PHI | Synthetic data only (a custom v2 generator); secret and PHI scanners in CI |

### CI/CD and release

- CI runs on Linux only (the standard `ubuntu-latest` runner), to stay within the GitHub free plan: build (warnings as errors, nullable on), tests, AOT smoke test, benchmarks (nightly or on a label), fuzzing (nightly), pack, sign, publish to NuGet.org.
- **Versioning:** one release train using MinVer or Nerdbank.GitVersioning.
- **API compatibility:** PublicApiAnalyzers plus package validation against the previous release.
- **Documentation:** a DocFX site with ADRs, a cookbook, and spec-browser pages generated from the IR.

## 16. Risks, open questions and decisions

The largest risks are getting the HL7 v2 database (and permission to publish models generated from it) and the accuracy of the merged Spec IR.

### Risks

| Risk | Likelihood | Impact | Mitigation |
| --- | --- | --- | --- |
| Inaccuracies between Spec IR sources | Medium | High | Reconciliation report; differential tests against HAPI |
| Agent code quality drifts | Medium | Medium | CLAUDE.md rules, analyzers, golden tests, human API review |
| Performance targets missed | Medium | Medium | Benchmarks from WP-1.2; index-only parse design |
| Editing introduces subtle wire changes | Medium | Medium | Byte-identity property tests; separate null and empty APIs |
| HL7 IP or database licensing | Low | Medium | Buy the database, legal review, strip descriptive text |
| HL7 v2 database not bought, or generated models can't be published openly | Medium | Low | Typed models are optional (ADR-021); the path-based core, transforms and anonymisation don't need them |

### Open questions

1. Does the project hold an HL7 membership? This decides whether specification text can appear in generated documentation.
2. Which v2 versions and events dominate your interfaces? An interface inventory sets test priorities; UK pathology commonly uses 2.3, 2.4 and 2.5.1.
3. Which bulk edits are needed first? This decides the first set of transform steps in M2.
4. Do downstream systems rely on HL7 null (`""`) in update messages such as ADT^A08 and ADT^A31?
5. When a message is forwarded, should the library generate a new MSH-10 automatically, or leave that to the handler?
6. Which non-issuable range should NHS-number-shaped pseudonyms use? This needs your information governance team.
7. Does audit need the change log with redacted values, and where should it be stored?
8. Which NuGet feed and package signing will be used for public releases?
9. Will HL7 International allow models generated from the HL7 v2 database to be published under an open-source licence?

### Decision records

| ADR | Decision | Rationale |
| --- | --- | --- |
| 001 | Target `net10.0`; `net11.0` optional | LTS until Nov 2028; .NET 8 and 9 ended 10 Nov 2026 |
| 002 | The generic model is the source of truth; typed models are views over it | Lossless, version-neutral, AOT-safe |
| 003 | Offline, checked-in code generation from the Spec IR; incremental generators only for consumer extensions | Build speed, reviewability, longevity |
| 004 | Multi-source IR: database, XSDs, v2+ and THO | No single free source is complete |
| 005 | ~~Build FHIR in-house~~ (superseded by ADR-020) | – |
| 006 | Lenient parse, strict write | Real-world v2 is non-conformant |
| 007 | MLLP on `Socket`, `SslStream` and Pipelines; Kestrel adapter optional | Minimal dependencies and backpressure |
| 008 | Results and diagnostics, no exceptions for data errors | Throughput and predictability |
| 009 | ~~CDA typed; other v3 as generic XML~~ (superseded by ADR-020) | – |
| 010 | Clean-room; no MPL or GPL code | Licence hygiene |
| 011 | One release train, semantic versioning, API compatibility gate | Coordinated releases |
| 012 | No C# 15-only features in the public API yet | .NET 11 is short-term support |
| 013 | Basic editing ships in M1 | Routing and normalising feeds need editing from the first release |
| 014 | Field-level copy-on-write overlay; the original buffer is never changed | Untouched content stays byte-identical, clones are cheap, ACKs use the received header |
| 015 | Null and empty are separate calls; `Set` with `""` is rejected by default | Stops values being deleted downstream by accident |
| 016 | Edits return `EditResult`; a rejected edit changes nothing; only API misuse throws | Consistent with ADR-008 |
| 017 | Segments have stable handles, and typed models hold handles | Typed views survive edits elsewhere in the message |
| 018 | Transforms are declarative and compiled; no runtime scripting engine; custom steps only through DI | AOT compatibility, security, reviewable change control |
| 019 | Anonymisation is its own package with keyed HMAC; keys come from configuration secrets | Keeps key handling out of general-purpose code |
| 020 | Defer FHIR, CDA, v3 and mapping; Mender is an HL7 v2 library | The main purpose is manipulating v2 messages; Firely covers FHIR; removes the largest and riskiest work |
| 021 | Typed models, spec metadata, validation and v2.xml are an optional M2 track in separate packages; the core never depends on them | M1 and the M2 core ship without buying the HL7 v2 database; path-based editing covers the main use |

## 17. Agent implementation plan

The build is split into 45 work packages (WPs) across M1, the M2 core, the optional M2 typed-models track and the 1.0 release; FHIR, CDA and mapping work packages are deferred (section 10). Each package is small, test-first and verifiable on its own. Four to six agents can work at once after WP-1.3.

### Repository layout

```text
/CLAUDE.md
/docs/adr/            /docs/design/
/global.json          (SDK 10.0.x)
/Directory.Build.props   /Directory.Packages.props
/spec-sources/        (checksummed; database export kept private)
/spec-ir/             (IR JSON)
/src/Mender.Hl7.*/
/tools/{CodeGen,SourceGenerators,Analyzers}/
/tests/<Project>.Tests/
/tests/corpus/v2/<version>/<event>/
/benchmarks/   /fuzz/   /samples/{AotSmoke,MllpEcho}/   /transforms/samples/
```

### Rules for agents (CLAUDE.md)

- Read this document and the relevant ADRs first. Touch only the projects your WP lists.
- Never hand-edit `*.g.cs` files. Change the generator or the IR, then regenerate.
- Nullable on, warnings as errors, `IsAotCompatible=true`. No reflection or `dynamic`. No new dependency without an ADR.
- Every public API needs XML docs and an entry in `PublicAPI.Unshipped.txt`.
- Test first: write the failing golden or unit test, then implement.
- No real PHI. Use the `Mender.Hl7.Testing` builders.
- Never copy code from nHapi, HAPI, Firely or Efferent.
- Core packages never reference `Mender.Hl7.V2.Model.*`, Validation or Xml (ADR-021).
- Edits never modify the original buffer; never write `""` except through `SetNull`.
- Before opening a pull request, run `dotnet build -warnaserror`, `dotnet test` and the AOT publish of `samples/AotSmoke`.

### Definition of done

A WP is done when its acceptance criteria are met, new code has at least 85% coverage, there are zero analyzer or AOT warnings, public API files are updated, hot paths have benchmarks, docs are updated, and the pull request lists new diagnostic codes and any ADR impact.

### Human gates

- ADR approvals.
- Public API review at the end of each phase.
- Licensing review in WP-2.2.
- Security sign-off in WP-8.2.

### M1: v2, basic editing and MLLP in production

Critical path: 0.1 → 0.2 → 1.1 → 1.2 → 1.3 → 1.4 → 1.8 → 1.9 → 4.2 → 3.2 → 3.5. Nothing in M1 needs typed models or the HL7 v2 database. ∥ means the WP can run in parallel once its dependencies are done.

| WP | Task | Depends on | Acceptance |
| --- | --- | --- | --- |
| 0.1 | Repo bootstrap: solution, props, central package management, analyzers, CI, AotSmoke | – | CI green on 3 OSes; AOT publish succeeds |
| 0.2 ∥ | Abstractions: `Result`, diagnostics, redaction, pooled buffers | 0.1 | Unit tests; success path allocation-free |
| 0.3 ∥ | Testing kit: golden-file helpers, synthetic v2 builder | 0.1 | Self-tests |
| 0.4 ∥ | Analyzers `MENDER001` and `MENDER002`, banned-API list | 0.1 | Analyzer tests |
| 1.1 | `EncodingCharacters` and all escapes | 0.2 | Per-escape tests; `unescape(escape(s)) == s` |
| 1.2 | Span-based lazy ER7 indexer and `ParserLimits` | 1.1 | NF-PERF-01 baseline; fuzz harness builds |
| 1.3 | Generic model, paths, `Freeze` | 1.2 | Byte-identical corpus round-trip |
| 1.4 ∥ | ER7 serializer | 1.3 | Round-trip and option tests |
| 1.5 ∥ | MSH-18 character sets and byte input | 1.2 | ISO 8859-1 and UTF-8 tests |
| 1.6 ∥ | Batch and file streaming | 1.3 | Constant-memory large-file test |
| 1.7 ∥ | SharpFuzz harnesses | 1.2 | 1-hour run clean; nightly job |
| 1.8 | Value edit layer: field overlay, `Set`, `Clear`, `SetNull`, value states, auto-expansion, `EditResult`, change log | 1.3, 1.4 | Edit property tests green; NF-EDIT-01 to 03 benchmarks in place |
| 1.9 | Structural edits: segment handles, insert, remove, move, repetitions, `Clone`, `RevertAll`, `ChangeEncodingCharacters`, `ChangeVersion`, `OriginalHeader`, `Freeze` with edits | 1.8 | Stale-handle, clone-isolation and re-escape tests green |
| 4.2 | ACK factory, original and enhanced modes, built from `OriginalHeader` | 1.9 | Golden ACKs for 2.1, 2.3, 2.5.1 and 2.9.1; edited MSH never misdirects an ACK |
| 3.1 | MLLP framer, Release 1 and 2 | 1.2 | Partial, garbage and oversize frame tests; fuzzed |
| 3.2 | MLLP server: TLS, Pipelines, Channels, limits | 3.1, 4.2 | NF-PERF-02; chaos tests; mutual TLS |
| 3.3 ∥ | MLLP client: pooling, correlation, retry, circuit breaker | 3.1 | Echo and timeout tests |
| 3.5 | Hosting, Options, OpenTelemetry, health checks | 3.2, 3.3 | Sample host runs; traces captured in tests |

### M2 core: transforms, anonymisation and file transport

These need only the M1 core. They never reference a Model package.

| WP | Task | Depends on | Acceptance |
| --- | --- | --- | --- |
| 3.4 ∥ | File transport | 1.6 | Watch and archive tests |
| 4.6 | Transform engine: schema, compiler, predicate language, atomic execution, dry run | 1.9 | Schema, fuzz and rollback tests green; AOT smoke app runs a transform; runs with no Model package installed |
| 4.7 ∥ | Value maps (memory, CSV with reload) and regex step | 4.6 | Map tests; regex timeout tests |
| 4.8 ∥ | Anonymisation package and `uk-test-data` profile | 4.6 | Leak test clean on the full synthetic corpus; determinism tests |
| 3.6 | Transforms as MLLP and file pipeline stages | 3.5, 4.6 | End-to-end: inbound message transformed, ACK reaches original sender |

### M2 optional: typed models, spec metadata and validation

Separate packages (ADR-021). They depend on buying the HL7 v2 database (WP-2.2) and on confirming that generated models may be published openly. WP-2.1, 2.3 and 2.4 can start without the database. These packages ship when ready and never block the M2 core or 1.0.

| WP | Task | Depends on | Acceptance |
| --- | --- | --- | --- |
| 2.1 ∥ | IR schema, model and validator | 0.1 | Schema tests |
| 2.2 ∥ | Importer: v2 database export to IR | 2.1 | 15 versions imported; counts reconcile with a published sample |
| 2.3 ∥ | Importer: v2.xml XSDs | 2.1 | Only known errata differ from 2.2 |
| 2.4 ∥ | Importer: THO tables and v2+ | 2.1 | Tables reconcile |
| 2.5 | Reconciler and `diff-ir` | 2.2, 2.3, 2.4 | Deterministic output; report reviewed |
| 2.6 | v2 emitter: types, segments, groups, state machines, registry | 2.5, 1.3 | V251 compiles; group binding matches HAPI |
| 2.7 ∥ | Generate all 15 version packages (one agent per 3 or 4 versions) | 2.6 | Compile, golden binding, AOT |
| 2.8 | `Model.Common` lineage | 2.7 | One handler passes across 2.3 to 2.9.1 |
| 2.9 ∥ | Z-segment incremental generator | 2.6 | Snapshot tests; AOT |
| 2.10 | Typed setters and `Add()` in the emitter; `AddSegment` placed by group rules | 2.6, 1.9 | Generated typed-and-path equivalence tests pass for every version |
| 2.11 | Write policies driven by IR metadata | 2.7, 1.8 | Policy matrix green on 2.3, 2.5.1 and 2.9.1 |
| 2.12 ∥ | Setters on `Model.Common` interfaces | 2.8, 2.10 | One edit routine passes on 2.3 to 2.9.1 |
| 4.1 | Validation core: structure, usage, length and type rules | 2.7 | Per-version tests; ERR mapping |
| 4.3 ∥ | Table validation | 4.1, 2.4 | Tests |
| 4.4 | Conformance profiles and compiler | 4.1 | Profile suite; parity with HAPI |
| 4.5 ∥ | v2.xml codec | 2.7 | ER7 and XML round-trip for 2.5 to 2.9; output is XSD-valid |
| 4.9 | Write policies inside transforms when spec metadata is installed | 4.6, 2.11 | Policy matrix runs through a transform |

### 1.0: hardening and release

| WP | Task | Depends on | Acceptance |
| --- | --- | --- | --- |
| 8.1 | Performance pass | M1, M2 core | Targets met, or an ADR explains why not |
| 8.2 ∥ | Threat model, 24-hour fuzz per harness, DSPT and DCB0129 artefacts | M1, M2 core | Sign-off |
| 8.3 ∥ | Docs, cookbook, nHapi migration guide | M1, M2 core | Published |
| 8.4 | API freeze, signing, SBOM | 8.1, 8.2, 8.3 | Packages on NuGet.org |
| 8.5 | Stretch: Kestrel `UseHl7Mllp()` adapter | 3.5 | Sample ASP.NET Core host passes the MLLP tests |

## 18. Glossary and sources

### Glossary

| Term | Meaning |
| --- | --- |
| ACK / NAK | Positive or negative acknowledgement (AA/AE/AR, or CA/CE/CR in enhanced mode) |
| Empty vs null | Empty: nothing sent, "no change". Null (`""`): delete the receiver's value |
| ER7 | The pipe-delimited v2 encoding |
| Field overlay | The editable copy of a field created on its first write |
| IR / Spec IR | The normalised, checked-in specification metadata all generated code comes from |
| MLLP | Minimal Lower Layer Protocol, the TCP framing for v2 |
| PHI | Protected health information |
| THO | terminology.hl7.org |
| v2+ | FHIR-based republication of v2 (informative) |
| WP | Work package: one agent-sized unit of the plan |
| Z-segment | A locally defined segment whose ID starts with Z |

### Caveats

- Performance targets are design goals, not measurements.
- Some status facts come from secondary sources and should be rechecked before committing to milestone dates: Mirth fork release dates and library release versions.
- The v2 version-year table is approximate; exact facts come from the Spec IR.

### Sources

- [HL7 Version 2.9.1 product brief](https://www.hl7.org/implement/standards/product_brief.cfm?product_id=649) and [HL7 v2 product brief](https://www.hl7.org/implement/standards/product_brief.cfm?product_id=516)
- [HL7 v2.xml schemas](https://www.hl7.org/implement/standards/product_brief.cfm?product_id=213)
- [HL7 v2+ (v2ig) build](https://build.fhir.org/ig/HL7/v2ig/) and [repository](https://github.com/HL7/v2ig)
- [terminology.hl7.org v2 code systems](https://terminology.hl7.org/codesystems-v2.html)
- [HL7 FAQs (licensing)](https://www.hl7.org/about/FAQs/)
- [HL7 v2 database FAQ](https://www.oemig.de/HL7/hl7dbfaq.htm)
- [HAPI v2 releases](https://github.com/hapifhir/hapi-hl7v2/releases), [HAPI v2 build notes](https://hapifhir.github.io/hapi-hl7v2/building.html) and [HAPI conformance profiles](https://hapifhir.github.io/hapi-hl7v2/conformance.html)
- [nHapi changelog](https://github.com/nHapiNET/nHapi/blob/master/CHANGELOG.md)
- [System.IO.Pipelines in .NET](https://learn.microsoft.com/en-us/dotnet/standard/io/pipelines)
- [MLLP reference](https://saga-it.com/docs/hl7/reference/mllp)
- [.NET 11 release coverage (InfoQ)](https://www.infoq.com/news/2026/11/dotnet-11-release/)
