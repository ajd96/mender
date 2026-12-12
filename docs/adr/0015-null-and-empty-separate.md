# ADR-015: Null and empty are separate calls; Set with the literal "" is rejected by default

- **Status:** Accepted
- **Date:** 2026-12-11

## Decision

Null and empty are separate calls; Set with the literal "" is rejected by default.

## Rationale

Stops values being deleted downstream by accident.

## Consequences

See the design document, section 16, and the sections it refers to.
