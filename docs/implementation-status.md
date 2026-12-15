# Implementation status

This file is the live record of what is built. The plan, with every work package's acceptance criteria, is section 17 of the [design document](design/system-design.md). Update this file in the same pull request as the code it describes.

## Current position

- **Last updated:** 2026-12-12
- **Milestone in progress:** M2 core (transforms, anonymisation and file transport); M1 waits only on the nightly fuzz run and the 8-core latency test
- **First green build:** 2026-12-12. `./build.sh` passes: strict build, 350 tests and the Native AOT smoke test.
- **M1 acceptance check:** 2026-12-12 (PR #3). 15 of 18 M1 packages are **Done**. Still open: WP-1.7 and WP-3.1 (first clean nightly fuzz run), WP-3.2 (p99 latency on 8 cores).
- **External blocker:** none for M1 or the M2 core. The optional typed-models track needs the HL7 v2 database for WP-2.2 ([ADR-021](adr/0021-typed-models-optional.md)).

## Status values

Use only these values in the Status column.

| Status | Meaning |
| --- | --- |
| Not started | No code yet. |
| Blocked | Cannot start or continue; the Notes column says why. |
| In progress | An agent or person is working on it; Owner and Updated are filled in. |
| Written | Code and tests are written but have not been compiled or run. |
| Builds | Compiles with a strict build (`-p:Hl7StrictBuild=true`); tests not yet all passing. |
| Tests pass | Strict build and all its tests pass, including the AOT smoke test where relevant. |
| Done | Tests pass, every acceptance criterion in section 17 is met, and the pull request is merged. |

## Rules for updating this file

1. **Pick work:** a work package is ready when every package in its Depends on column is **Done**. The ∥ mark means it can run in parallel with other ready packages.
2. **Claim it:** set Status to **In progress**, put your name or agent session in Owner, and today's date in Updated. Commit that change on its own first, so two agents don't claim the same package.
3. **Finish it:** set the new Status, the pull request number, and the date. Put anything a later agent must know in Notes (deviations from the design, known gaps, follow-ups).
4. **Log it:** add one line to the change log at the end of this file.
5. Never mark a package **Done** with failing tests, open analyzer or AOT warnings, or unmet acceptance criteria. Use **Tests pass** and say what is missing in Notes.
6. If the design changes, add or update a decision record in `docs/adr/` and the design document in the same pull request.

## M1: v2, basic editing and MLLP

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0.1 | Repo bootstrap: solution, props, central package management, analyzers, CI, AotSmoke | – | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | First green build on .NET SDK 10.0.1xx. PublicApiAnalyzers and BannedApiAnalyzers added (ADR-022); package versions checked and updated; `dotnet test` uses Microsoft.Testing.Platform (`global.json`). RS0026/RS0027 off until the WP-8.4 API review. |
| 0.2 ∥ | Abstractions: `Result`, diagnostics, redaction, pooled buffers | 0.1 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | Masking redactor only; Microsoft.Extensions.Compliance.Redaction integration optional later. Pooled buffers live in `Mender.Hl7.V2` internals (`SharedText`, `ArrayPool`), not as a public Abstractions type. Success path proven allocation-free by test. |
| 0.3 ∥ | Testing kit: golden-file helpers, synthetic v2 builder | 0.1 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | `SyntheticMessages`, `Hl7Assert`, `Hl7Snapshot`, `Hl7Assert.MatchesGoldenFile`; self-tests in `tests/Mender.Hl7.Testing.Tests`. Verify dropped by owner decision on 2026-12-12 (licence declaration needed in every consuming build); built-in golden-file helpers instead (ADR-022). |
| 0.4 ∥ | Analyzers `MENDER001` and `MENDER002`, banned-API list | 0.1 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | Packed into `Mender.Hl7.V2`; used by `samples/MllpEcho`. Banned-API list in `eng/BannedSymbols.txt`, enforced on every `src` project. |
| 1.1 | `EncodingCharacters` and all escapes | 0.2 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.2 | Span-based lazy ER7 indexer and `ParserLimits` | 1.1 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | NF-PERF-01 baseline in `docs/benchmarks.md`: 2.26 µs and 7.3 KB, so not yet at target (WP-8.1). |
| 1.3 | Generic model, paths, `Freeze` | 1.2 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.4 ∥ | ER7 serializer | 1.3 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.5 ∥ | MSH-18 character sets and byte input | 1.2 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.6 ∥ | Batch and file streaming | 1.3 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | One encoding per batch file; per-message MSH-18 inside a batch is not honoured. Constant-memory test streams 74 MB. |
| 1.7 ∥ | SharpFuzz harnesses | 1.2 | Done | #3 | 2026-12-14 | Claude (M1 acceptance thread) | Harnesses in `fuzz/`; nightly one-hour run per harness in `.github/workflows/nightly.yml`. Nightly 2026-12-14: escape, mllp, path and transform clean for one hour each; er7 did not start because its seed was git-ignored (`crash-*`), renamed in #16. er7 clean for one hour in nightly run 49222098984; all five harnesses have now run clean. |
| 1.8 | Value edit layer: field overlay, `Set`, `Clear`, `SetNull`, value states, auto-expansion, `EditResult`, change log | 1.3, 1.4 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | Overlay stores values as strings, not pooled buffers. NF-EDIT-02 baseline is about 3 µs per first Set (target 300 ns); see `docs/benchmarks.md` and WP-8.1. |
| 1.9 | Structural edits: segment handles, insert, remove, move, repetitions, `Clone`, `RevertAll`, `ChangeEncodingCharacters`, `ChangeVersion`, `OriginalHeader`, `Freeze` with edits | 1.8 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | `ChangeEncodingCharacters` decodes delimiter escapes (`\F\`, `\S\`, ...) and re-escapes for the new set, so every value keeps its text. Other escapes keep their content. |
| 4.2 | ACK factory, original and enhanced modes, built from `OriginalHeader` | 1.9 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | Golden ACKs in `tests/Mender.Hl7.V2.Ack.Tests/golden/`. |
| 3.1 | MLLP framer, Release 1 and 2 | 1.2 | Done | #3 | 2026-12-14 | Claude (M1 acceptance thread) | Partial, garbage and oversize frame tests pass. Clean one-hour `mllp` fuzz run on 2026-12-14 (nightly run 49209700696). |
| 3.2 | MLLP server: TLS, Pipelines, Channels, limits | 3.1, 4.2 | Done | #3 | 2026-12-14 | Claude (M1 acceptance thread) | One message at a time per connection (natural backpressure) instead of a bounded channel. Kestrel adapter in WP-8.5. Mutual TLS and chaos tests pass; throughput about 77,000 msg/s on 4 cores. Latency: paced load test (`Mender.Hl7.Benchmarks latency`) runs nightly on the free standard Linux runner, 4 cores rather than 8 (Ashleigh, 2026-12-13); local 4-core run: p99 0.30 ms at 5,000 msg/s. Nightly 2026-12-14 on the 4-core runner: p99 0.30 ms, 300,000 messages, no failures. |
| 3.3 ∥ | MLLP client: pooling, correlation, retry, circuit breaker | 3.1 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 3.5 | Hosting, Options, OpenTelemetry, health checks | 3.2, 3.3 | Done | #3 | 2026-12-12 | Claude (M1 acceptance thread) | Traces and metrics captured in `TelemetryTests`; MllpEcho smoke test in CI. |

## M2 core: transforms, anonymisation and file transport

Needs only M1. Never reference a Model package from these.

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 3.4 ∥ | File transport | 1.6 | Done | #4 | 2026-12-12 | Claude (M2 core thread) | `FileListener` (watcher plus polling, stability check, batch files, ACK files, archive, delete or quarantine with a value-free `.errors.txt`) and `FileMessageWriter` (atomic write). A failed file moves whole; accepted messages in it are not undone. Hosting registration comes with WP-3.6. |
| 4.6 | Transform engine: schema, compiler, predicate language, atomic execution, dry run | 1.9 | Done | #4 | 2026-12-12 | Claude (M2 core thread) | JSON only: YAML needs a package and an ADR. `map` and `replace` are rejected until WP-4.7. Atomic runs use the new `Hl7Message.CreateCheckpoint`/`RestoreCheckpoint`. Fuzz target `transform` added to the nightly job; an in-process mutation test runs in CI. AOT smoke app runs a transform. |
| 4.7 ∥ | Value maps (memory, CSV with reload) and regex step | 4.6 | Done | #5 | 2026-12-12 | Claude (M2 core thread) | `IValueMap`, `InMemoryValueMap`, `CsvValueMap` (RFC 4180, reload on change, previous table kept on a bad reload); `map` and `replace` steps. A half-written CSV can be read on reload, so files should be replaced atomically. |
| 4.8 ∥ | Anonymisation package and `uk-test-data` profile | 4.6 | Done | #6 | 2026-12-13 | Claude (M2 core thread) | `Mender.Hl7.V2.Anonymisation`: pseudonymise, shiftDate, generalise, redact, drop; `uk-test-data` profile; leak check with rollback; NHS-number range or invalid check digit; `AnonymisationStep` for transforms. Leak test clean on all synthetic messages and corpus files; determinism and linkage tests. Coverage 95%. |
| 3.6 | Transforms as MLLP and file pipeline stages | 3.5, 4.6 | Done | #7 | 2026-12-13 | Claude (M2 core thread) | `TransformingMessageHandler` in V2.Transform (rejection acknowledged AR by default, AE configurable); Hosting: `AddHl7Transform`, `AddHl7TransformFile`, `AddHl7TransformCompiler`, `UseTransform` on MLLP and file listeners, hosted `AddHl7FileListener`, file listeners in the health check. Hosting now references V2.Transform and Transport.File. End-to-end MLLP and file tests check that the ACK goes to the original sender after MSH is rewritten. Outbound transforms are a direct `Apply` call; no client-side stage. |

## M2 optional: typed models, spec metadata and validation

Separate packages ([ADR-021](adr/0021-typed-models-optional.md)). They never block M2 core or 1.0. WP-2.1, 2.3 and 2.4 can start without the database.

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 2.1 ∥ | IR schema, model and validator | 0.1 | Done | #9 | 2026-12-13 | Claude (M2 core thread) | `tools/Mender.Hl7.CodeGen` (`hl7gen`): IR model (`IrVersion` and items), source-generated JSON reader and canonical writer, `SpecIrValidator` (`HL7GEN-IR-0001` to `0019`), `hl7gen validate-ir`. Schema in `spec-ir/schema/spec-ir.schema.json`; one file per version, `spec-ir/<version>.json`. No IR files yet (WP-2.2 to 2.4). Repetitions: `maxRepetitions` 1 or more, -1 for unbounded. Message structures keep groups as nested elements; the state machine is built by the emitter (WP-2.6). |
| 2.2 ∥ | Importer: v2 database export to IR | 2.1 | Blocked | | 2026-12-11 | | Needs the purchased HL7 v2 database export in `spec-sources/private/` (git-ignored). |
| 2.3 ∥ | Importer: v2.xml XSDs | 2.1 | Not started | |  | | Can start once 2.1 is done; needs the public v2.xml schemas in `spec-sources/`. |
| 2.4 ∥ | Importer: THO tables and v2+ | 2.1 | Done | #10, #11 | 2026-12-13 | Claude (M2 core thread) | `hl7gen import-tho` (#10) reads the committed THO v2 tables (`spec-sources/tho`, CC0, checksummed) into a tables-only IR per version (`HL7GEN-THO-0001` to `0007`). `hl7gen import-v2plus` (#11) reads v2+ segments and data types from the local, git-ignored `spec-sources/v2plus` (`HL7GEN-V2P-0001` to `0006`); structures and events are not imported. Tables reconcile: every v2+ data type reference resolves; 207 v2+ table references are missing from THO, left for the reconciler (2.5). |
| 2.5 | Reconciler and `diff-ir` | 2.2, 2.3, 2.4 | Not started | |  | |  |
| 2.6 | v2 emitter: types, segments, groups, state machines, registry | 2.5, 1.3 | Not started | |  | |  |
| 2.7 ∥ | Generate all 15 version packages (one agent per 3 or 4 versions) | 2.6 | Not started | |  | |  |
| 2.8 | `Model.Common` lineage | 2.7 | Not started | |  | |  |
| 2.9 ∥ | Z-segment incremental generator | 2.6 | Not started | |  | |  |
| 2.10 | Typed setters and `Add()` in the emitter; `AddSegment` placed by group rules | 2.6, 1.9 | Not started | |  | |  |
| 2.11 | Write policies driven by IR metadata | 2.7, 1.8 | Not started | |  | |  |
| 2.12 ∥ | Setters on `Model.Common` interfaces | 2.8, 2.10 | Not started | |  | |  |
| 4.1 | Validation core: structure, usage, length and type rules | 2.7 | Not started | |  | |  |
| 4.3 ∥ | Table validation | 4.1, 2.4 | Not started | |  | |  |
| 4.4 | Conformance profiles and compiler | 4.1 | Not started | |  | |  |
| 4.5 ∥ | v2.xml codec | 2.7 | Not started | |  | |  |
| 4.9 | Write policies inside transforms when spec metadata is installed | 4.6, 2.11 | Not started | |  | |  |

## 1.0: hardening and release

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 8.1 | Performance pass | M1, M2 core | Done | #18, #19 | 2026-12-14 | Claude (M2 core thread) | Part 1 (#18) allocation cuts; part 2 (#19) lazy component trees and in-place re-edits. Targets revised in ADR-023 (Ashleigh chose the middle path, 2026-12-14). Results in docs/benchmarks.md. |
| 8.2 ∥ | Threat model, 24-hour fuzz per harness, DSPT and DCB0129 artefacts | M1, M2 core | In progress | #20, #21, #22, #23, #24, #25 | 2026-12-15 | Claude (M2 core thread) | 24-hour fuzz: `fuzz-soak.yml`, five chained 5-hour stages per harness with the corpus carried over, started by hand on free runners (Ashleigh, 2026-12-14). Threat model, DSPT notes, DCB0129 hazard log template and SECURITY.md in #21. The 60-second test run 49246556385 proved the chaining. Full soak run 49251759831 failed in stage 1 on the transform harness (a libFuzzer timeout: nested counted repetition such as `(.{1,999}){4}` takes seconds in the non-backtracking engine and slips past the regex timeout); #23 refuses such patterns at compile time (HL7V2-XFRM-0010). Rerun 49531216901 failed the same way after 80 minutes: an edit to `PID-3.9999996` built ten million components; #24 rejects edits past `MaxFieldsPerSegment` or the new `ParserLimits.MaxComponents` (HL7V2-EDIT-0013) before building anything. Third run 49602979665 crashed after 57 minutes: a `replace` that doubled a value in a loop grew it past the largest string; #25 adds `TransformBudget.MaxWrittenCharacters` (default 4 Mi, HL7V2-XFRM-0109), checked before each replacement is built. Maintainer sign-off recorded (Ashleigh, 2026-12-14); exposed-listener limits documented in the cookbook. Done after a clean soak. |
| 8.3 ∥ | Docs, cookbook, nHapi migration guide | M1, M2 core | Done | #14 | 2026-12-13 | Claude (M2 core thread) | Started before M1 is Done (Ashleigh, 2026-12-13). Markdown in `docs/` only, no site (Ashleigh, 2026-12-13). Recipes live in `tests/Mender.Hl7.Docs.Tests`; `MENDER_ACCEPT_GOLDEN=1` copies them into the docs. Revisit before 1.0 for API changes from 8.1 and 8.4. |
| 8.4 | API freeze, signing, SBOM | 8.1, 8.2, 8.3 | Not started | |  | |  |
| 8.5 | Stretch: Kestrel `UseHl7Mllp()` adapter | 3.5 | Done | #12 | 2026-12-13 | Claude (M2 core thread) | New package `Mender.Hl7.Transport.Mllp.Kestrel` (`UseHl7Mllp()`), using the ASP.NET Core shared framework. The connection loop moved to the public `MllpConnectionProcessor` in Transport.Mllp, shared with `MllpServer`. 12 tests run an ASP.NET Core host (ACKs, AE, ordering, split and oversize frames, idle timeout, TLS via `UseHttps`, loopback rule, DI). Sample `samples/KestrelMllp`. |

## Deferred

FHIR, CDA, other HL7 v3 content and mapping are out of scope for 1.0 ([ADR-020](adr/0020-defer-fhir-cda-and-mapping.md)). Their former work packages (5.x, 6.x and 7.x) are no longer tracked here.

## Known gaps

- Group paths (`PATIENT_RESULT[1]/...`) parse, but reads return "missing" and writes are rejected unless the optional typed models are installed (WP-2.6).
- `AddSegment` appends at the end on the generic model; group-aware placement comes with the optional WP-2.10.
- Benchmark baselines (`docs/benchmarks.md`) miss NF-PERF-01 and NF-EDIT-02; WP-8.1 owns the fix.

## Change log

Newest first. One line per change: date, work packages, what changed, pull request.

| Date | WP | Change | PR |
| --- | --- | --- | --- |
| 2026-12-15 | 8.2 | Transform output budget (`TransformBudget.MaxWrittenCharacters`, HL7V2-XFRM-0109); found by the fuzz soak. | #25 |
| 2026-12-15 | 8.2 | Edits past the field, component or repetition limits are rejected before anything is built (`ParserLimits.MaxComponents`, HL7V2-EDIT-0013); found by the fuzz soak. | #24 |
| 2026-12-15 | 8.2 | Transform patterns whose nested repetitions multiply past 300 are refused at compile time; found by the fuzz soak. | #23 |
| 2026-12-14 | 8.2 | Maintainer sign-off on the threat model and hazard log template; cookbook gives lower MLLP limits for exposed listeners. | #22 |
| 2026-12-14 | 8.2 | Threat model, data protection (DSPT) notes, DCB0129 hazard log template, SECURITY.md. Full fuzz soak started. | #21 |
| 2026-12-14 | 8.2 | Fuzz soak workflow: five chained 5-hour stages per harness (25 hours), corpus carried between stages. | #20 |
| 2026-12-14 | 8.1, 8.2 | PR #19 merged: 8.1 Done. 8.2 claimed. | |
| 2026-12-14 | 8.1 | Part 2: lazy component trees, in-place re-edits; ADR-023 revises NF-PERF-01 and NF-EDIT-02. Tests pass. | #19 |
| 2026-12-14 | 8.1 | Performance pass part 1: overlay array, cached path text, copy-free splitting, shared segment IDs, block-reserved segment IDs. Parse 7.3 → 5.5 KB, first Set 2.3 → 1.6 KB. | #18 |
| 2026-12-14 | 8.1 | PR #17 merged: M1 Done. 8.1 claimed. | |
| 2026-12-14 | 1.7, M1 | Nightly run 49222098984: all five fuzz harnesses (er7 included) clean for one hour each, latency passes. 1.7 Done, so every M1 work package is Done. | #17 |
| 2026-12-14 | 1.7, 3.1, 3.2 | Nightly run 49209700696 (started by hand; the 02:00 schedule did not fire): latency p99 0.30 ms at 5,000 msg/s on 4 cores, four fuzz harnesses clean. 3.1 and 3.2 Done. er7 seed renamed so Git tracks it; 1.7 waits for a clean er7 run. | #16 |
| 2026-12-14 | 3.2, 8.3 | PR #14 merged (8.3 Done). MLLP server frees a connection slot before closing the socket, so a peer that reconnects at once after an idle close is not refused (fixes an intermittent failure of `Connections_over_the_limit_are_refused_until_a_slot_frees` on main). | #15 |
| 2026-12-13 | 3.2, 8.3 | PR #13 merged. Docs as Markdown in the repo: index, getting started, concepts, cookbook, diagnostics reference, nHapi migration guide; samples compiled and checked by `Mender.Hl7.Docs.Tests`. Moved three change-log lines that had landed in the M1 table. Tests pass. | #14 |
| 2026-12-13 | 3.2, 8.3, 8.5 | Paced MLLP latency test added to the nightly benchmarks job (4-core free runner). 8.5 merged (Done). 8.3 claimed. | |
| 2026-12-13 | 8.5 | Kestrel adapter `UseHl7Mllp()` in a new package, shared `MllpConnectionProcessor`, sample host. Tests pass. | #12 |
| 2026-12-13 | 2.4, 8.5 | 2.4 merged (Done). 8.5 claimed. 2.3 waits for the v2.xml XSDs (not reachable from the build container). | |
| 2026-12-13 | 2.4 | v2+ importer for segments and data types; IR allows withdrawn elements without a data type and the `Varies` type. Tests pass. | #11 |
| 2026-12-13 | 2.4 | THO v2 tables committed with checksums; `import-tho` importer and tests. v2+ importer still to do. | #10 |
| 2026-12-13 | 2.1, 2.4 | 2.1 merged (Done). 2.4 claimed. | #10 |
| 2026-12-13 | 2.1 | Spec IR model, schema, canonical JSON and validator in the new `hl7gen` tool. Tests pass. | #9 |
| 2026-12-13 | 2.1 | PR #8 merged. WP-2.1 claimed. | |
| 2026-12-13 | 1.7, 3.6 | PR #7 merged: 3.6 Done. Fixed the three crashes from the first nightly fuzz run (MSH-18 read with no field separator, group `[*]` in paths, invalid UTF-8 in transform definitions) with regression tests and seeds. CI now runs on Linux only. 1.7 and 3.1 wait for a clean nightly run. | #8 |
| 2026-12-13 | 3.6 | Transforms as MLLP and file pipeline stages; hosted file listener. Tests pass. | #7 |
| 2026-12-13 | 4.8, 3.6 | PR #6 merged: 4.8 Done (PV1-44 and PV1-45 shifted too). WP-3.6 claimed. | |
| 2026-12-12 | 4.8 | Anonymisation package (`Mender.Hl7.V2.Anonymisation`) and `uk-test-data` profile, `HL7V2-ANON-*` diagnostics. Tests pass. | #6 |
| 2026-12-12 | 4.7, 4.8 | PR #5 merged: 4.7 Done. WP-4.8 claimed. | |
| 2026-12-12 | 4.7 | Value maps (memory and CSV with reload) and the `map` and `replace` steps. Tests pass. | #5 |
| 2026-12-12 | 4.6, 3.4, 4.7 | PR #4 merged: 4.6 and 3.4 Done. WP-4.7 claimed. | |
| 2026-12-12 | 4.6, 3.4 | Transform engine (`Mender.Hl7.V2.Transform`) and file transport (`Mender.Hl7.Transport.File`); edit checkpoints in V2; `hl7.transform.duration` and `hl7.file.files` metrics; `transform` fuzz target. Both Tests pass. | #4 |
| 2026-12-12 | M1 | Acceptance check: public API and banned-API analyzers (ADR-022), package updates, Testing kit self-tests and golden-file helpers, golden ACKs, large-file, stale-handle, serializer, mutual TLS, chaos, timeout and telemetry tests, nightly fuzz and benchmark workflow, benchmark baselines. 15 packages Done (Verify dropped for built-in golden-file helpers). | #3 |
| 2026-12-12 | 0.1, 1.9, M1 | First green build: fixed restore errors (NU1510, NU1701, NU1902/3), `ChangeEncodingCharacters` keeps value text, async disposal in a hosting test. M1 moved to Tests pass. | |
| 2026-12-11 | 0.1 | Added `ArchitectureTests` enforcing ADR-021 (core never depends on optional typed-model packages). Written, not yet run. | |
| 2026-12-11 | 2.x, 4.x | Typed models, spec metadata, validation and v2.xml moved to an optional M2 track (ADR-021); M2 split into core and optional; WP-4.9 added. | |
| 2026-12-11 | – | Project renamed Mender; FHIR, CDA and mapping deferred (ADR-020); M3 and M4 removed from the plan. | |
| 2026-12-11 | 0.1–0.4, 1.1–1.9, 3.1–3.3, 3.5, 4.2 | M1 runtime, tests, samples, benchmarks and fuzz harnesses written (not yet compiled). | |
