# Implementation status

This file is the live record of what is built. The plan, with every work package's acceptance criteria, is section 17 of the [design document](design/system-design.md). Update this file in the same pull request as the code it describes.

## Current position

- **Last updated:** 2026-12-12
- **Milestone in progress:** M1 (v2, basic editing and MLLP)
- **First green build:** 2026-12-12. `./build.sh` passes: strict build, 243 tests and the Native AOT smoke test. M1 packages are at **Tests pass**; each still needs its section 17 acceptance criteria checked before **Done**.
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
| 0.1 | Repo bootstrap: solution, props, central package management, analyzers, CI, AotSmoke | – | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | First green build on .NET SDK 10.0.1xx. Still missing for Done: PublicApiAnalyzers (seed `PublicAPI.Shipped.txt`), package versions in `Directory.Packages.props` are still the offline picks. |
| 0.2 ∥ | Abstractions: `Result`, diagnostics, redaction, pooled buffers | 0.1 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | Masking redactor only; Microsoft.Extensions.Compliance.Redaction integration optional later. |
| 0.3 ∥ | Testing kit: Verify helpers, synthetic v2 builder | 0.1 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | `SyntheticMessages`, `Hl7Assert`. Verify snapshot helpers not added yet. |
| 0.4 ∥ | Analyzers `MENDER001` and `MENDER002`, banned-API list | 0.1 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | Packed into `Mender.Hl7.V2`; used by `samples/MllpEcho`. Banned-API list not added yet. |
| 1.1 | `EncodingCharacters` and all escapes | 0.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.2 | Span-based lazy ER7 indexer and `ParserLimits` | 1.1 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.3 | Generic model, paths, `Freeze` | 1.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.4 ∥ | ER7 serializer | 1.3 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.5 ∥ | MSH-18 character sets and byte input | 1.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 1.6 ∥ | Batch and file streaming | 1.3 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | One encoding per batch file; per-message MSH-18 inside a batch is not honoured. |
| 1.7 ∥ | SharpFuzz harnesses | 1.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | Harnesses in `fuzz/`; nightly CI job not scheduled yet. |
| 1.8 | Value edit layer: field overlay, `Set`, `Clear`, `SetNull`, value states, auto-expansion, `EditResult`, change log | 1.3, 1.4 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | Overlay stores values as strings, not pooled buffers. Measure NF-EDIT-02 before optimising. |
| 1.9 | Structural edits: segment handles, insert, remove, move, repetitions, `Clone`, `RevertAll`, `ChangeEncodingCharacters`, `ChangeVersion`, `OriginalHeader`, `Freeze` with edits | 1.8 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | `ChangeEncodingCharacters` now decodes delimiter escapes (`\F\`, `\S\`, ...) and re-escapes for the new set, so every value keeps its text. Other escapes keep their content. |
| 4.2 | ACK factory, original and enhanced modes, built from `OriginalHeader` | 1.9 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 3.1 | MLLP framer, Release 1 and 2 | 1.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 3.2 | MLLP server: TLS, Pipelines, Channels, limits | 3.1, 4.2 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) | One message at a time per connection (natural backpressure) instead of a bounded channel. Kestrel adapter not included. |
| 3.3 ∥ | MLLP client: pooling, correlation, retry, circuit breaker | 3.1 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |
| 3.5 | Hosting, Options, OpenTelemetry, health checks | 3.2, 3.3 | In progress | | 2026-12-12 | Claude (M1 acceptance thread) |  |

## M2 core: transforms, anonymisation and file transport

Needs only M1. Never reference a Model package from these.

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 3.4 ∥ | File transport | 1.6 | Not started | |  | |  |
| 4.6 | Transform engine: schema, compiler, predicate language, atomic execution, dry run | 1.9 | Not started | |  | |  |
| 4.7 ∥ | Value maps (memory, CSV with reload) and regex step | 4.6 | Not started | |  | |  |
| 4.8 ∥ | Anonymisation package and `uk-test-data` profile | 4.6 | Not started | |  | |  |
| 3.6 | Transforms as MLLP and file pipeline stages | 3.5, 4.6 | Not started | |  | |  |

## M2 optional: typed models, spec metadata and validation

Separate packages ([ADR-021](adr/0021-typed-models-optional.md)). They never block M2 core or 1.0. WP-2.1, 2.3 and 2.4 can start without the database.

| WP | Task | Depends on | Status | PR | Updated | Owner | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 2.1 ∥ | IR schema, model and validator | 0.1 | Not started | |  | | Can start now; does not need the database. |
| 2.2 ∥ | Importer: v2 database export to IR | 2.1 | Blocked | | 2026-12-11 | | Needs the purchased HL7 v2 database export in `spec-sources/private/` (git-ignored). |
| 2.3 ∥ | Importer: v2.xml XSDs | 2.1 | Not started | |  | | Can start once 2.1 is done; needs the public v2.xml schemas in `spec-sources/`. |
| 2.4 ∥ | Importer: THO tables and v2+ | 2.1 | Not started | |  | | Can start once 2.1 is done; needs the THO tables and v2+ packages in `spec-sources/`. |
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
| 8.1 | Performance pass | M1, M2 core | Not started | |  | |  |
| 8.2 ∥ | Threat model, 24-hour fuzz per harness, DSPT and DCB0129 artefacts | M1, M2 core | Not started | |  | |  |
| 8.3 ∥ | Docs, cookbook, nHapi migration guide | M1, M2 core | Not started | |  | |  |
| 8.4 | API freeze, signing, SBOM | 8.1, 8.2, 8.3 | Not started | |  | |  |
| 8.5 | Stretch: Kestrel `UseHl7Mllp()` adapter | 3.5 | Not started | |  | |  |

## Deferred

FHIR, CDA, other HL7 v3 content and mapping are out of scope for 1.0 ([ADR-020](adr/0020-defer-fhir-cda-and-mapping.md)). Their former work packages (5.x, 6.x and 7.x) are no longer tracked here.

## Known gaps

- Group paths (`PATIENT_RESULT[1]/...`) parse, but reads return "missing" and writes are rejected unless the optional typed models are installed (WP-2.6).
- `AddSegment` appends at the end on the generic model; group-aware placement comes with the optional WP-2.10.
- Package versions in `Directory.Packages.props` were chosen offline; check them with `dotnet list package --outdated`.

## Change log

Newest first. One line per change: date, work packages, what changed, pull request.

| Date | WP | Change | PR |
| --- | --- | --- | --- |
| 2026-12-12 | 0.1, 1.9, M1 | First green build: fixed restore errors (NU1510, NU1701, NU1902/3), `ChangeEncodingCharacters` keeps value text, async disposal in a hosting test. M1 moved to Tests pass. | |
| 2026-12-11 | 0.1 | Added `ArchitectureTests` enforcing ADR-021 (core never depends on optional typed-model packages). Written, not yet run. | |
| 2026-12-11 | 2.x, 4.x | Typed models, spec metadata, validation and v2.xml moved to an optional M2 track (ADR-021); M2 split into core and optional; WP-4.9 added. | |
| 2026-12-11 | – | Project renamed Mender; FHIR, CDA and mapping deferred (ADR-020); M3 and M4 removed from the plan. | |
| 2026-12-11 | 0.1–0.4, 1.1–1.9, 3.1–3.3, 3.5, 4.2 | M1 runtime, tests, samples, benchmarks and fuzz harnesses written (not yet compiled). | |
