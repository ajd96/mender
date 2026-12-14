# Benchmark baselines

Baselines for the non-functional targets in design section 2. They are a starting point for the performance pass (WP-8.1), not a claim that the targets are met. The nightly workflow runs the full suite and uploads the reports.

## 2026-12-12 baseline

Measured with BenchmarkDotNet 0.15.8 `--job short` on .NET 10.0.1xx, Linux x64, 4 vCPU (Intel Xeon @ 2.30 GHz, shared cloud host). Short jobs are noisy; treat differences under about 20% as noise.

| Target | Benchmark | Measured | Allocated | Target | Met? |
| --- | --- | --- | --- | --- | --- |
| NF-PERF-01 | `ParseBenchmarks.ParseText` (~2 KB ADT^A01) | 2.26 µs | 7.34 KB | ≤ 2 µs, ≤ 3 allocations | No (close on time; allocations not yet counted per call) |
| NF-PERF-01 | `ParseBenchmarks.ParseBytes` | 2.50 µs | 7.48 KB | as above | No |
| NF-EDIT-02 | `EditBenchmarks.SetOneValue` (first write to a field) | ~3.0 µs | 2.27 KB | ≤ 300 ns, 1 allocation | No (about 10×) |
| NF-EDIT-03 | `EditBenchmarks.WriteTenEdits` | ~2.6 µs (median) | 2.95 KB | ≤ 5 µs | Yes, at the median |
| – | `WriteBenchmarks.WriteUnedited` | 305 ns | 2.02 KB | – | – |
| – | `EditBenchmarks.TenEdits` (10 Set calls) | 21 µs | 17.6 KB | – | – |
| – | `AckBenchmarks.CreateAck` | 6.9 µs | 15.9 KB | – | – |
| NF-PERF-02 (throughput part) | `MllpThroughputBenchmarks.SendWithAck` (16 clients, loopback, plain TCP) | 12.9 µs per message, about 77,000 messages/s | 22.9 KB | ≥ 20,000 messages/s on 8 cores | Yes on 4 cores, with client and server sharing them |

NF-EDIT-01 (untouched segments and fields stay byte-identical) is a correctness property; it is checked by the edit property tests, not a benchmark.

## 2026-12-14: performance pass, part 1 (WP-8.1)

Allocation-focused changes, no change to behaviour or the public API:

- Edited fields live in a small sorted array (`FieldOverlay`) instead of a `SortedDictionary`.
- `Hl7Path.ToString()` is computed once per path, not on every edit.
- Fields are split into repetitions and components without allocating a string per part first.
- Segment IDs and version numbers share cached strings; each parse reserves its segment IDs with one atomic operation; the segment list is sized up front; the per-segment field-count check runs only on segments long enough to exceed the limit.

Allocations per operation (BenchmarkDotNet, deterministic):

| Benchmark | Before | After |
| --- | --- | --- |
| `ParseText` (~2 KB ADT^A01) | 7.34 KB | 5.53 KB |
| `ParseBytes` | 7.48 KB | 5.67 KB |
| `EditBenchmarks.SetOneValue` (first write) | 2.27 KB | 1.56 KB |
| `EditBenchmarks.TenEdits` | 17.6 KB | 12.6 KB |
| `AckBenchmarks.CreateAck` | 15.9 KB | 12.7 KB |

Time, steady state, on a message that has already been read once (so the lazy index exists), 20,000 fresh messages per run, same 4-vCPU host before and after:

| Operation | Before | After |
| --- | --- | --- |
| `Set("PID-5.1", ...)` with a parsed path | 1.84 µs, 2.2 KB | 1.01 µs, 1.3 KB |
| `Set("PID-5.1", ...)` after a read of the field | 1.11 µs, 2.1 KB | 0.70 µs, 1.2 KB |
| `Set("PID-8", ...)` after a read | 0.65 µs, 1.2 KB | 0.49 µs, 0.7 KB |
| `ParseText` (BenchmarkDotNet short job) | 2.26 µs | 2.07–2.17 µs |

Where the targets stand:

- **NF-PERF-01** (≤ 2 µs, ≤ 3 allocations): time is within noise of the target on this shared host. The allocation count is not met: a parse allocates the message, its shared text, three lists and one node per segment. The per-segment node gives every segment a stable handle (design section 7).
- **NF-EDIT-02** (≤ 300 ns, 1 allocation): not met. A first write to a field turns that field into an editable tree (field, repetitions, components, sub-component lists), records an `Hl7Change`, and the first edit of a segment creates its overlay. That is about 0.5–1 µs and 10 to 20 small allocations, depending on the field's shape.
- The `EditBenchmarks` times use `IterationSetup` and are dominated by cold caches on this host, so their times are not comparable between runs; their allocation figures are.

## 2026-12-14: performance pass, part 2 (WP-8.1)

- Components read from the original text keep their raw text and split into sub-components only when one is edited or read on its own.
- A plain write to one position of a field that is already edited changes the overlay in place instead of a copy.

| Measurement | Part 1 | Part 2 |
| --- | --- | --- |
| `EditBenchmarks.SetOneValue` allocated | 1.56 KB | 1.29 KB |
| `EditBenchmarks.TenEdits` allocated | 12.6 KB | 10.0 KB |
| `AckBenchmarks.CreateAck` allocated | 12.7 KB | 11.9 KB |
| `Set("PID-5.1")` after a read (steady state) | 0.70 µs, 1.2 KB | 0.65 µs, 0.9 KB |
| Second `Set` to the same field (steady state) | 1.13 µs, 0.87 KB | 0.55 µs, 0.17 KB |

With these, NF-PERF-01 and NF-EDIT-02 are met as revised by [ADR-023](adr/0023-performance-targets-after-8-1.md). The original 300 ns and 1-allocation edit target, and the 3-allocation parse target, would need a different editing core; the ADR records why that was not done.

## NF-PERF-02 latency (paced load test)

NF-PERF-02 also asks for p99 ACK latency under 5 ms at a steady 5,000 messages per second. BenchmarkDotNet reports means, not percentiles under a fixed rate, so a separate paced load test measures it: `latency` mode of the benchmarks project. It runs an `MllpServer` on loopback, sends at a fixed rate over 8 connections, and fails if p99 is 5 ms or more, the achieved rate is under 98% of the target, or any send fails.

The nightly workflow runs it on GitHub's free standard Linux runner (4 cores, shared by client and server) and uploads `mllp-latency.md` with the benchmark reports. The target names 8 cores; by Ashleigh's decision of 2026-12-13 only the free runner is used, so the result is a pessimistic stand-in.

| Date | Cores | Target msg/s | Achieved msg/s | Connections | Measured | p50 ms | p90 ms | p99 ms | p99.9 ms | max ms | Failures | p99 < limit |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 2026-12-13 | 4 | 5000 | 4999 | 8 | 100000 | 0.11 | 0.17 | 0.30 | 1.07 | 66.19 | 0 | Yes |
| 2026-12-14 (nightly, GitHub runner) | 4 | 5000 | 5000 | 8 | 300000 | 0.06 | 0.08 | 0.30 | 0.55 | 4.30 | 0 | Yes |

The row above is from the 4 vCPU build container (20 s measured after 5 s warm-up), not from a GitHub runner.

## How to run

```bash
dotnet run -c Release --project benchmarks/Mender.Hl7.Benchmarks -- --filter '*'
dotnet run -c Release --project benchmarks/Mender.Hl7.Benchmarks -- latency --rate 5000 --seconds 60 --warmup 10 --connections 8 --p99-ms 5
```
