# ADR-022: Public API and banned-API analyzers

- **Status:** Accepted
- **Date:** 2026-12-12
- **Related:** [ADR-011](0011-single-release-train.md), design sections 15 and 17

## Decision

Add two Roslyn analyzer packages to every project under `src/`, as build-only references (`PrivateAssets=all`), so neither becomes a dependency of the published packages:

| Package | Why |
| --- | --- |
| `Microsoft.CodeAnalysis.PublicApiAnalyzers` | Every public API change must be recorded in `PublicAPI.Unshipped.txt` (design section 17). This is the API compatibility gate of ADR-011. |
| `Microsoft.CodeAnalysis.BannedApiAnalyzers` | Enforces the banned-API list in `eng/BannedSymbols.txt`: reflection, `dynamic` binders, `Reflection.Emit`, `Expression.Compile` and console output, which the rules forbid in runtime packages. |

Both are pinned to 4.14, the Roslyn version the rest of the build uses, so they load in every .NET 10 SDK.

## Consequences

- A new public member without a `PublicAPI.Unshipped.txt` entry fails the strict build (RS0016). Moving entries to `PublicAPI.Shipped.txt` is part of each release (WP-8.4).
- Calling a banned API in `src/` fails the strict build (RS0030).
- RS0026 and RS0027 (overloads with optional parameters) are switched off until the public API review in WP-8.4, because the current overloads follow the API sketches in design section 13.

## Snapshot tests: no Verify

Design section 15 named Verify for snapshot tests. Verify now requires a sponsorship or licence declaration in every consuming build, so on 2026-12-12 the owner chose not to use it. `Mender.Hl7.Testing` provides framework-neutral golden-file helpers instead: `Hl7Snapshot` turns a message into stable text (one segment per line, MSH-7 and MSH-10 scrubbed by default) and `Hl7Assert.MatchesGoldenFile` compares it with a checked-in file, writing `<file>.received` on a mismatch. Setting `MENDER_ACCEPT_GOLDEN=1` rewrites the golden files after a reviewed change.
