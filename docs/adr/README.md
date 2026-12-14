# Architecture decision records

Each record is accepted as of 11 December 2026. To change a decision, add a new record that supersedes it; don't edit an accepted one.

| ADR | Decision |
| --- | --- |
| [001](0001-target-net10.md) | Target `net10.0`; `net11.0` optional |
| [002](0002-generic-model-source-of-truth.md) | The generic message model is the source of truth; typed models are views over it |
| [003](0003-offline-code-generation.md) | Offline, checked-in code generation from the Spec IR; incremental generators only for consumer extensions |
| [004](0004-multi-source-spec-ir.md) | The Spec IR merges the HL7 v2 database, the v2.xml XSDs, v2+ and the THO tables |
| [005](0005-build-fhir-in-house.md) | Superseded by ADR-020: build FHIR in-house |
| [006](0006-lenient-in-strict-out.md) | Parse leniently, write strictly |
| [007](0007-mllp-on-pipelines.md) | MLLP on Socket, SslStream and System.IO.Pipelines; Kestrel adapter optional |
| [008](0008-results-not-exceptions.md) | Return results and diagnostics; no exceptions for data errors |
| [009](0009-cda-typed-v3-generic.md) | Superseded by ADR-020: CDA typed, v3 generic |
| [010](0010-clean-room.md) | Clean-room implementation; no MPL or GPL code |
| [011](0011-single-release-train.md) | One release train, semantic versioning, API compatibility gate |
| [012](0012-no-csharp15-public-api.md) | No C# 15-only features in the public API yet |
| [013](0013-basic-editing-in-m1.md) | Basic message editing ships in M1 |
| [014](0014-copy-on-write-overlay.md) | Field-level copy-on-write overlay; the original buffer is never changed |
| [015](0015-null-and-empty-separate.md) | Null and empty are separate calls; Set with the literal "" is rejected by default |
| [016](0016-edit-result.md) | Edits return EditResult; a rejected edit changes nothing; only API misuse throws |
| [017](0017-stable-segment-handles.md) | Segments have stable handles, and typed models hold handles |
| [018](0018-declarative-transforms.md) | Transforms are declarative and compiled; no runtime scripting engine; custom steps only through DI |
| [019](0019-anonymisation-package.md) | Anonymisation is its own package with keyed HMAC; keys come from configuration secrets |
| [020](0020-defer-fhir-cda-and-mapping.md) | Defer FHIR, CDA, v3 and mapping; Mender is an HL7 v2 library |
| [021](0021-typed-models-optional.md) | Typed models, spec metadata, validation and v2.xml are an optional M2 track; the core never depends on them |
| [022](0022-public-api-and-banned-api-analyzers.md) | PublicApiAnalyzers and BannedApiAnalyzers on every runtime package |
| [023](0023-performance-targets-after-8-1.md) | Keep per-segment nodes and the field-tree overlay; revised parse and first-edit targets after WP-8.1 |
