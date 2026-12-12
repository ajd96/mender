# Instructions for AI agents (Claude and others)

Read this file first, every session.

## Before you start

1. Read [docs/design/system-design.md](docs/design/system-design.md) (at least sections 1, 5, 7 and 17) and the ADRs in `docs/adr/` that your work package touches.
2. Read [docs/implementation-status.md](docs/implementation-status.md) to see what is done and what is ready.
3. Pick a ready work package (WP): every package in its Depends on column is **Done**. If nothing has a green build yet, start with WP-0.1.
4. Claim it in `implementation-status.md` (Status **In progress**, Owner, Updated) and commit that change on its own before writing code.
5. Work only on the projects your work package lists.

## Rules

- **Never hand-edit `*.g.cs` files.** Change the generator or the Spec IR, then regenerate.
- Nullable on, `IsAotCompatible=true`, no warnings in a strict build (`dotnet build -p:Hl7StrictBuild=true`).
- **No reflection**, `dynamic`, `Reflection.Emit`, `Expression.Compile` or runtime scripting in runtime packages (`src/`).
- **No new package dependency** without a new ADR in `docs/adr/`. Versions go only in `Directory.Packages.props`.
- **Data errors are diagnostics, not exceptions** (ADR-008). Throw only for API misuse and unrecoverable transport faults.
- **Edits never modify the original buffer** (ADR-014). Never write `""` except through `SetNull` (ADR-015).
- **No PHI** in logs, traces, metric tags, exception messages or diagnostic messages. Diagnostic messages are fixed text; values go in `SensitiveArguments`.
- Every public type and member gets XML documentation.
- **Test first**: write the failing test, then implement. Use `Mender.Hl7.Testing` for synthetic data.
- **No real patient data**, ever.
- **Clean-room**: never copy code from nHapi, HAPI, Firely, Efferent or other HL7 libraries. Study them only.
- **Core never depends on typed models** (ADR-021): Abstractions, V2, V2.Ack, Transport.*, Hosting, V2.Transform and V2.Anonymisation never reference `Mender.Hl7.V2.Model.*`, Validation or Xml. `ArchitectureTests` in `tests/Mender.Hl7.Abstractions.Tests` fails the build if one does, directly or through another project.
- HL7 corpus files (`*.hl7`) use `\r` segment terminators; never normalise their line endings.

## Before opening a pull request

```bash
dotnet build -p:Hl7StrictBuild=true
dotnet test
dotnet publish samples/AotSmoke -c Release   # must finish with no trim or AOT warnings
```

Then update `docs/implementation-status.md` following its "Rules for updating this file": set the Status (only the listed values), PR, Updated and Notes, and add a line to its change log. List any new diagnostic codes and ADR impact in the pull request description.

## Definition of done

Acceptance criteria met; at least 85% coverage on new code; zero analyzer or AOT warnings; public API documented; benchmarks for hot paths; docs updated.
