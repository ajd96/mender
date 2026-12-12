# ADR-022: Build and test tooling packages

- **Status:** Accepted
- **Date:** 2026-12-12
- **Related:** [ADR-011](0011-single-release-train.md), design section 15

## Decision

Add three packages, all from the design's existing plan (section 15 and section 17), none of them shipped as a runtime dependency of the core:

| Package | Used by | Why |
| --- | --- | --- |
| `Microsoft.CodeAnalysis.PublicApiAnalyzers` | every project under `src/` (build only, `PrivateAssets=all`) | Every public API change must be recorded in `PublicAPI.Unshipped.txt`. This is the API compatibility gate of ADR-011. |
| `Microsoft.CodeAnalysis.BannedApiAnalyzers` | every project under `src/` (build only, `PrivateAssets=all`) | Enforces the banned-API list in `eng/BannedSymbols.txt`: reflection, `dynamic` binders, `Reflection.Emit`, `Expression.Compile`, console output and other APIs the rules forbid in runtime packages. |
| `Verify`, `Verify.XunitV3` | `Mender.Hl7.Testing.Verify` (new package) and test projects | Snapshot (golden file) helpers for HL7 messages, as section 15 asks for. The package references only the framework-neutral `Verify` package; test projects add `Verify.XunitV3`. |

Both Roslyn analyzers are pinned to 4.14, the same Roslyn version as the rest of the build, so they load in every .NET 10 SDK.

## Consequences

- A new public member without a `PublicAPI.Unshipped.txt` entry fails the strict build (RS0016). Moving entries to `PublicAPI.Shipped.txt` is part of each release (WP-8.4).
- Calling a banned API in `src/` fails the strict build (RS0030).
- The Verify helpers live in their own package, `Mender.Hl7.Testing.Verify`, so `Mender.Hl7.Testing` stays AOT-compatible and usable from `samples/AotSmoke`. The new package is test-time only, opts out of `IsAotCompatible` and the banned-API list (Verify uses reflection), and no runtime package references it.
