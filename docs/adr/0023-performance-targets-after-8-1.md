# ADR-023: Performance targets after the 8.1 performance pass

- **Status:** Accepted
- **Date:** 2026-12-14
- **Related:** design sections 2 (NF-PERF-01, NF-EDIT-02) and 7, [benchmarks](../benchmarks.md), WP-8.1

## Context

Two targets in design section 2 were not met after the performance pass:

- **NF-PERF-01**: a lazy parse of a ~2 KB ADT^A01 in at most 2 µs and 3 allocations. Time is now about 2.1 µs on the shared 4-vCPU reference host, within its noise. Allocations are about 5.5 KB: the message, its shared text, three lists, the segment array and one node per segment.
- **NF-EDIT-02**: one `Set` on a parsed 2 KB message in at most 300 ns and 1 allocation. A first write to a field now takes about 0.5 to 1 µs and 0.6 to 1.3 KB in 10 to 20 allocations, depending on the field's shape and whether the segment was already indexed. A second write to the same field takes about 0.55 µs and 170 bytes.

Meeting both as written needs a different core:

- one node per segment is what gives every segment a stable handle that survives inserts, removes and moves (design section 7). Three allocations per parse would mean a flat table of offsets and handles created on demand;
- one allocation per first write would mean splicing the new value into a copy of the field's text, instead of turning the field into an editable tree, and re-parsing that text on every later edit of the same field.

Ashleigh chose (2026-12-14) a middle path: take the low-risk gains, then record what is left here, rather than rework the editing core that M1 just proved out.

## Decision

1. The core keeps per-segment nodes and the field-tree overlay.
2. The targets become:

   | Target | Was | Now |
   | --- | --- | --- |
   | NF-PERF-01 | ≤ 2 µs, ≤ 3 allocations | ≤ 2.5 µs on the reference host; allocations grow with the number of segments (one node each) plus a fixed handful per message, and parse allocates under 3 bytes per input character on the benchmark message |
   | NF-EDIT-02 | ≤ 300 ns, 1 allocation | First write to a field ≤ 1.5 µs and ≤ 2 KB; a later write to the same field ≤ 1 µs and ≤ 512 bytes |

   NF-PERF-02, NF-EDIT-01 and NF-EDIT-03 are unchanged.
3. The reference host is GitHub's free standard Linux runner (4 cores), the same one the nightly benchmarks use (Ashleigh, 2026-12-13).

## Consequences

- Edits stay simple to reason about: a rejected edit never leaves a half-edited field, and checkpoints keep deep copies.
- A workload that writes one field in each of millions of messages pays about 1 µs per message for the edit. That is small next to parsing, MLLP and I/O, which cost several microseconds per message.
- If a user needs the original targets, the place to start is an opt-in "splice" write path for `Set` on a single position, behind the same API. It would be a new work package, not part of 1.0.
