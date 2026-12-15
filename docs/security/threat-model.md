# Threat model

- **Status:** Signed off by the maintainer (2026-12-14)
- **Date:** 2026-12-14
- **Scope:** the runtime packages under `src/` at 1.0: parser and editor, ACKs, MLLP client and server (plain and Kestrel), file transport, hosting, transforms and value maps, anonymisation. The code generator under `tools/` runs at build time on trusted inputs and is out of scope, except where noted.
- **Method:** STRIDE per trust boundary, then the controls in the code and what is left for the deployer.

Mender is a library. It runs inside someone else's integration engine or service, so the deployer owns hosting, network placement, secrets, logging sinks and audit. This model says what the library does to keep that job safe, and what it leaves to the deployer.

## Assets

| Asset | Why it matters |
| --- | --- |
| Message content (PHI) | Special-category health data under UK GDPR. Disclosure is the main harm. |
| Message integrity | A changed value (wrong patient, wrong result, deleted allergy) can cause clinical harm. |
| Delivery and acknowledgement | A lost, duplicated or wrongly acknowledged message can delay care or corrupt a record. |
| Availability of the listener | Feeds stop and messages queue upstream. |
| Anonymisation keys | Anyone with the key can link pseudonyms back to people. |
| Transform and value-map files | They decide how every message is rewritten: configuration as code. |

## Trust boundaries

```mermaid
flowchart LR
  Sender["Sending system<br/>(untrusted bytes)"] -->|MLLP over TCP or TLS| Server["MllpServer / Kestrel"]
  Drop["Shared folder<br/>(untrusted files)"] -->|file listener| Listener["FileListener"]
  Server --> Parser["Parser and editor"]
  Listener --> Parser
  Config["Transform, value-map,<br/>profile files"] -->|trusted directories only| Transform["Transform engine"]
  Parser --> Transform --> Handler["Deployer's handler"]
  Handler --> Client["MllpClient"] -->|MLLP| Receiver["Receiving system<br/>(untrusted ACKs)"]
  Parser -.diagnostics, logs, traces, metrics.-> Telemetry["Log and telemetry sinks"]
```

1. **Network → MLLP server.** Every byte is attacker-controlled, including frame sizes and timing.
2. **Shared folder → file listener.** Anyone who can write to the inbox controls file content, size and timing.
3. **Receiver → MLLP client.** ACKs come from another system and may be wrong, slow or hostile.
4. **Configuration files → transform engine.** Transform, value-map and anonymisation inputs change behaviour for every message.
5. **Library → telemetry.** Anything the library logs, traces or counts may end up in a less protected store.

## Threats and controls

### Spoofing

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| An unknown system connects and sends messages. | Mutual TLS (`RequireClientCertificate`, a validator callback); `AllowedRemoteAddresses`. | Issue and rotate client certificates; firewall rules. |
| A client is tricked into talking to the wrong receiver. | TLS with server certificate validation, `TargetHost`, optional revocation checks. | Trust store, revocation policy. |
| A sender claims to be another system in MSH-3/4. | None at the library level; MSH is data. | Map certificates to allowed MSH-3/4 values in the handler. |

### Tampering

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| Bytes changed in transit. | TLS. Plain TCP off loopback is refused unless `AllowInsecureTransport` is set (also on Kestrel endpoints). | Keep TLS on. |
| An edit corrupts data outside the field it targets. | Edits go to an overlay; untouched bytes are copied unchanged (NF-EDIT-01, property tests). Values are escaped by default. | — |
| A partial edit or transform leaves a half-changed message. | Rejected edits change nothing; transforms and anonymisation are atomic through checkpoints. | — |
| A literal `""` deletes data downstream by accident. | `Set` refuses it (`HL7V2-EDIT-0003`); null is explicit through `SetNull`. | — |
| A malicious transform or value map rewrites every message. | Files load only from `TrustedDirectories`, with size limits and schema checks; custom steps only from DI. | Protect those directories like code; review changes. |
| A file in the inbox is swapped while it is read. | Files are read only after they stop changing (`StableFor`); outbound files appear under their final name only when complete. | Restrict write access to the inbox. |

### Repudiation

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| No record of what changed a message. | `Hl7Message.Changes` lists every edit with path, kind and transform step, without values by default. | Persist the change log with the message ID in an audit store. |
| A sender denies sending, or a receiver denies an ACK. | ACKs echo the control ID; the client checks MSA-2 against MSH-10 (`MLLP-0004`). | Keep message and ACK logs per the retention policy. |

### Information disclosure

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| PHI in logs, traces, metric tags or exception text. | Diagnostic messages are fixed text; values only in `SensitiveArguments`. Log events, spans and tags carry no values. `Hl7Message.ToString()` is a summary. Analyzer `MENDER001` flags logging message text. | Don't log `SensitiveArguments` or raw messages; protect log stores. |
| PHI on the wire. | TLS by default off loopback. | — |
| PHI left in memory or on disk. | Pooled buffers are returned on dispose (not zeroed); the file listener deletes or archives processed files. | Encrypt disks; set archive retention; consider process isolation. |
| Test data that is still identifiable. | `uk-test-data` profile with keyed pseudonyms, date shifting and a leak check that refuses to return a leaky message (`HL7V2-ANON-0001`). | Keep the key secret; review profiles for local Z-segments. |
| Change log values captured in audit. | Off by default; when on, values pass through `IPhiRedactor`. | Choose a redactor that fits the audit store. |

### Denial of service

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| Huge frames or messages. | `MaxFrameBytes` (16 MB default) and parser limits on length, segments, fields and repetitions. | Lower limits to what the feed needs. |
| Slow or idle connections hold slots. | `FrameTimeout`, `IdleTimeout`, `HandshakeTimeout`, `MaxConnections`. | — |
| Many connections each sending a large frame. | Per-connection frame limit. **Residual:** the worst case is `MaxConnections × MaxFrameBytes` (100 × 16 MB with defaults). | Lower `MaxConnections` or `MaxFrameBytes` for exposed listeners (see the [cookbook](../cookbook.md#host-listeners-and-clients)). |
| Pathological input that makes parsing slow or crashes it. | Linear parser, no recursion on input; fuzzed nightly and in a 25-hour soak per harness (er7, escape, mllp, path, transform). | — |
| Regular expressions with catastrophic backtracking. | Transforms use `RegexOptions.NonBacktracking` with a timeout. | — |
| A transform that runs forever or grows the message without bound. | Per-message operation, time and output budgets (`HL7V2-XFRM-0103`, `0104`, `0109`); edits past the field, component and repetition limits are refused (`HL7V2-EDIT-0009`, `0013`). | — |
| Inbox flooded with files. | `MaxFileBytes`, `MaxFilesPerScan`, polling interval. | Disk quotas on the share. |
| Retry storms against a failing receiver. | Back-off, circuit breaker, no retry after send unless `RetryAfterSend`. | — |

### Elevation of privilege

| Threat | Control | Left to the deployer |
| --- | --- | --- |
| Code execution through configuration. | No reflection, `dynamic`, `Expression.Compile` or scripting in `src/` (banned-API analyzer); custom steps are compiled code registered in DI. | — |
| XML external entities. | No XML parsing in the runtime core. The code generator reads XML with DTD processing prohibited. | — |
| Path traversal through file names. | Outbound and ACK file names are generated, not taken from message content; the listener works only inside its configured folders. | Run with least-privilege file access. |
| Vulnerable dependencies. | Central package management, few dependencies, ADR per new package. | Keep packages updated. |

## Residual risks and follow-ups

1. **Memory under many large frames.** Defaults allow 1.6 GB in flight. The cookbook's hosting section now gives lower limits for exposed listeners (2 MB frames, 20 connections: about 40 MB), as Ashleigh agreed on 2026-12-14. The defaults stay as they are, so existing internal feeds with large embedded documents keep working.
2. **Pooled buffers are not cleared on return.** PHI may stay in process memory until reused. Acceptable for a library in a trusted process; documented here.
3. **MSH identity is not authenticated.** Deployers must bind certificates to sending systems themselves.
4. **Supply chain.** Package signing and an SBOM are in WP-8.4.

## Sign-off

| Role | Name | Date |
| --- | --- | --- |
| Maintainer | Ashleigh (ajd96) | 2026-12-14 |
| Security reviewer | Not yet assigned; an independent review is recommended before 1.0 | |
