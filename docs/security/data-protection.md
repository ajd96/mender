# Data protection and the DSPT

Health data is special-category personal data under UK GDPR and the Data Protection Act 2018. NHS organisations and their suppliers evidence their controls through the annual Data Security and Protection Toolkit (DSPT). Mender is a library, so it does not hold a DSPT submission of its own. This page lists what it contributes to yours.

| DSPT area | What Mender provides | What you still do |
| --- | --- | --- |
| Personal confidential data | No PHI in diagnostics, logs, traces or metric tags; `ToString()` summaries; analyzer `MENDER001` | Protect log stores; never log `SensitiveArguments` or raw messages |
| Staff responsibilities | Docs and cookbook state the rules: no real patient data in tests, issues or samples | Train staff; include in your IG policies |
| Process reviews | Change log per message; transforms reviewed as code | Keep audit trails; review transform changes |
| Responding to incidents | Stable diagnostic codes; health checks; telemetry without PHI | Alerting, incident process, breach reporting |
| Continuity planning | Error folders, ACK-based delivery, explicit "delivery unknown" | Backups, failover, replay procedures |
| Unsupported systems | .NET 10 LTS; dependencies kept minimal and listed | Patch the runtime and packages |
| IT protection | TLS by default off loopback; mutual TLS; limits and timeouts ([threat model](threat-model.md)) | Network segmentation, certificates, firewalls |
| Accountable suppliers | MIT licence, public source, decision records, signed packages and SBOM (WP-8.4) | Record Mender in your supplier and asset registers |

## Test data

Use `Mender.Hl7.Testing.SyntheticMessages`, or make test data with `Mender.Hl7.V2.Anonymisation` and the `uk-test-data` profile. Pseudonymised data is still personal data under UK GDPR while the key exists, so treat the key and the output with care, and agree its use with your Data Protection Officer.
