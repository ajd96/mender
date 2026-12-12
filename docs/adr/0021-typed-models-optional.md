# ADR-021: Typed models are an optional M2 track

- **Status:** Accepted
- **Date:** 2026-12-11
- **Amends:** [ADR-002](0002-generic-model-source-of-truth.md), [ADR-003](0003-offline-code-generation.md), [ADR-004](0004-multi-source-spec-ir.md)

## Decision

Generated typed models, the Spec IR and code generator, typed setters, write policies, validation, conformance profiles and v2.xml form an optional track in M2. They ship as separate packages (`Mender.Hl7.V2.Model.*`, `Mender.Hl7.V2.Validation`, `Mender.Hl7.V2.Xml`).

The core never depends on them: `Mender.Hl7.Abstractions`, `V2`, `V2.Ack`, `Transport.*`, `Hosting`, `V2.Transform` and `V2.Anonymisation` must build, test and run with no Model package referenced.

## Rationale

- The main use is changing HL7 v2 message data, and path-based reading and editing already covers all 15 versions.
- Typed models need the purchased HL7 v2 database, and it is not yet confirmed that models generated from it may be published under an open-source licence.
- The track is about 17 work packages. Keeping it off the critical path lets M1, the M2 core and 1.0 ship without it.

## Consequences

- M1 is the path-based core, ACKs, MLLP and hosting. M2 is split into **M2 core** (transforms, anonymisation, file transport) and **M2 optional** (WP 2.1 to 2.12, 4.1, 4.3, 4.4, 4.5 and the new 4.9).
- `Mender.Hl7.V2.Transform` depends only on `Mender.Hl7.V2`. WP-4.6 no longer waits for write policies (WP-2.11). Policies apply inside transforms only when spec metadata is installed (WP-4.9).
- WP-4.7 value maps no longer depend on the THO tables (WP-2.4).
- 1.0 hardening (WP 8.1 to 8.3) covers M1 and the M2 core. Optional packages ship when ready.
- Group paths and group-aware `AddSegment` stay unavailable on the generic model until the optional packages exist.
- `Hl7Message.As<TModel>()` and `IHl7MessageModel<T>` stay in the core as extension points; they cost nothing when no Model package is installed.
- No code already written changes.
- `ArchitectureTests` (in `tests/Mender.Hl7.Abstractions.Tests`) reads every `src/*/*.csproj` and fails if a core project reaches an optional package through project or package references.
