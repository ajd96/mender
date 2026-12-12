# ADR-020: Defer FHIR, CDA, v3 and mapping; Mender is an HL7 v2 library

- **Status:** Accepted
- **Date:** 2026-12-11
- **Supersedes:** [ADR-005](0005-build-fhir-in-house.md), [ADR-009](0009-cda-typed-v3-generic.md)

## Decision

FHIR, CDA, other HL7 v3 content and v2-to-FHIR or CDA-to-FHIR mapping are out of scope for 1.0. The project is renamed Mender and published as open source, focused on reading, changing and exchanging HL7 v2 messages.

## Rationale

- The main purpose is manipulating HL7 v2 message data.
- The Firely .NET SDK (BSD-3-Clause) is healthy and already covers FHIR for .NET.
- FHIR, CDA and mapping were the largest and riskiest part of the plan (milestones M3 and M4, 21 work packages).

## Consequences

- Milestones M3 and M4 and work packages 5.x, 6.x and 7.x are removed from the plan. WP-8.5 becomes the Kestrel adapter.
- The FHIR NPM packages and CDA schemas are no longer specification sources.
- The `map` transform step uses in-memory and CSV tables only (no FHIR ConceptMap).
- The previous design is archived in `docs/design/archive/system-design-with-fhir-and-cda.md`.
- To reopen any area, write a new ADR that supersedes this one and keep that area in its own packages, so the v2 core never depends on it.
