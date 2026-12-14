# Mender documentation

Mender is an HL7 v2 library for .NET 10. These pages are plain Markdown and live next to the code, so they change in the same pull request as the behaviour they describe. Every code sample is compiled and run by `tests/Mender.Hl7.Docs.Tests`.

## Using Mender

| Page | Read it when |
| --- | --- |
| [Getting started](getting-started.md) | You are new to Mender: install, parse, edit, ACK, and host a listener. |
| [Concepts](concepts.md) | You want the model behind the API: paths, value states, edits, diagnostics and PHI rules. |
| [Cookbook](cookbook.md) | You have a task in mind and want working code for it. |
| [Diagnostics reference](diagnostics.md) | A result carries a diagnostic code and you want to know what it means. |
| [Migrating from nHapi](migrating-from-nhapi.md) | You have code on nHapi and want to move it. |

## Building Mender

| Page | What it holds |
| --- | --- |
| [System design](design/system-design.md) | Architecture, requirements and the work-package plan. |
| [Decision records](adr/) | Why each major choice was made. |
| [Implementation status](implementation-status.md) | Which work packages are done, in progress or blocked. |
| [Benchmarks](benchmarks.md) | Performance baselines and the MLLP latency check. |
| [Threat model](security/threat-model.md) | Trust boundaries, threats, controls and residual risks. |
| [Data protection and the DSPT](security/data-protection.md) | What Mender contributes to a DSPT submission. |
| [Hazard log template](safety/hazard-log.md) | DCB0129 starting point for systems that use Mender. |
| [Spec sources](../spec-sources/README.md) | Which HL7 inputs the code generator reads and how they are licensed. |

## Keeping the docs right

- A sample in these pages sits between `<!-- recipe: name -->` and the end of the code block that follows it. The code comes from the matching `// recipe: name` block in `tests/Mender.Hl7.Docs.Tests`. Change the test, then run `MENDER_ACCEPT_GOLDEN=1 dotnet test --project tests/Mender.Hl7.Docs.Tests` to copy the code into the docs.
- The tests fail when a sample in the docs differs from its test, when a recipe is shown nowhere, when a diagnostic code is missing from the [diagnostics reference](diagnostics.md), or when a relative link is broken.
- Use synthetic data only. Never paste a real message into an issue, a doc or a test.
