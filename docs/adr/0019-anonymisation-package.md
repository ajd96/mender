# ADR-019: Anonymisation is its own package with keyed HMAC; keys come from configuration secrets

- **Status:** Accepted
- **Date:** 2026-12-11

## Decision

Anonymisation is its own package with keyed HMAC; keys come from configuration secrets.

## Rationale

Keeps key handling out of general-purpose code.

## Consequences

See the design document, section 16, and the sections it refers to.
