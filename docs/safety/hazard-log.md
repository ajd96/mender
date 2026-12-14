# Clinical safety: hazard log (DCB0129 template)

Mender is a software component, not a medical device or a health IT system on its own. Under DCB0129 the **manufacturer** of the health IT system that uses Mender owns the clinical safety case, the Clinical Safety Officer (CSO) sign-off and the hazard log. Under DCB0160 the **deploying organisation** owns deployment safety. This page gives them a starting point: the hazards Mender can contribute to, the controls in the library, and what they must still do.

Copy this log into your own safety case, add your system's hazards, and score them with your organisation's risk matrix. The likelihood and severity columns are left blank on purpose: they depend on how and where Mender is used.

## How Mender can contribute to harm

| ID | Hazard | Possible cause in Mender | Effect | Library controls | Deployer actions | Severity | Likelihood | Risk |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| HZ-01 | A value is changed or lost in transit through the integration | Edit or transform writes the wrong field; a bug corrupts untouched content | Wrong data in the receiving record (e.g. result, allergy, demographics) | Untouched bytes copied unchanged (NF-EDIT-01, property tests); atomic edits and transforms; change log | Test transforms against real-shaped synthetic data; review transform changes; reconcile counts | | | |
| HZ-02 | Receiver's stored value deleted by accident | Empty and null confused; literal `""` sent | Data deleted downstream | Separate value states; `Set` refuses `""` (`HL7V2-EDIT-0003`) | Decide per field whether empty means "unchanged" or "delete" | | | |
| HZ-03 | Message lost | Connection fails; handler error; file moved to the error folder unseen | Result or order never arrives | ACK-based delivery; `MLLP-0001`/`0002` tell sent from maybe-sent; error folder with `.errors.txt`; health checks | Monitor error folders, NAK rates and health checks; alert on queues | | | |
| HZ-04 | Message duplicated | Retry after an unknown delivery | Duplicate orders or results | No retry after send unless `RetryAfterSend`; `MLLP-0002` flags unknown delivery | Make receivers idempotent on MSH-10, or reconcile before resending | | | |
| HZ-05 | Message acknowledged but not processed | Handler accepts before storing | Sender believes delivery succeeded | Handler decides the outcome; exceptions become AE | Store before returning accept | | | |
| HZ-06 | Message sent to the wrong patient record | Identifier transform or value map wrong | Data attached to the wrong patient | Value maps can reject unknown values (`onMissing: reject`); dry runs | Clinical review of identifier mappings; reconcile against the PAS | | | |
| HZ-07 | Wrong character set changes names or text | MSH-18 missing or wrong | Misspelt names, failed matching | MSH-18 handling; `HL7V2-PARSE-0010` warning; default encoding option | Agree encodings with each sender; monitor the warning | | | |
| HZ-08 | Date or time shifted wrongly | Time zone missing; anonymisation used on live data | Wrong timing of events | `Hl7DateTime` keeps precision and offset; anonymisation is a separate package, opt-in | Never run anonymisation on live feeds; agree time zone conventions | | | |
| HZ-09 | Feed stops | Listener overloaded or down | Delayed care information | Limits, timeouts, circuit breaker, health checks | Capacity planning; monitoring and on-call | | | |
| HZ-10 | Test data still identifies a person | Profile misses a local field | Disclosure of patient data | Leak check refuses leaky output (`HL7V2-ANON-0001`) | Review the profile for local Z-segments; keep keys secret | | | |

## Evidence Mender provides

- Test suites (unit, property, round-trip, chaos for MLLP), run on every pull request.
- Nightly fuzzing per harness and a 25-hour soak (WP-8.2).
- The [threat model](../security/threat-model.md).
- The change log on every message, for audit.

## Review of this template

| Role | Name | Date |
| --- | --- | --- |
| Mender maintainer | Ashleigh (ajd96) | 2026-12-14 |

## Sign-off (deploying manufacturer)

| Role | Name | Date |
| --- | --- | --- |
| Clinical Safety Officer | | |
