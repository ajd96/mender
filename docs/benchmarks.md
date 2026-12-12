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

NF-PERF-02 also asks for p99 ACK latency under 5 ms at a steady 5,000 messages per second. That needs a paced load test with latency percentiles, which is not written yet; BenchmarkDotNet reports means, not percentiles under a fixed rate.

## How to run

```bash
dotnet run -c Release --project benchmarks/Mender.Hl7.Benchmarks -- --filter '*'
```
