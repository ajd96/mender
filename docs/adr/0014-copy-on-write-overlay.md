# ADR-014: Field-level copy-on-write overlay; the original buffer is never changed

- **Status:** Accepted
- **Date:** 2026-12-11

## Decision

Field-level copy-on-write overlay; the original buffer is never changed.

## Rationale

Untouched content stays byte-identical, clones are cheap, and ACKs use the header as received.

## Consequences

See the design document, section 16, and the sections it refers to.
