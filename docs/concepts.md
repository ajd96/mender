# Concepts

This page explains the model behind the API. The [system design](design/system-design.md) has the full reasoning; this is what you need to use the library well.

## The message

An `Hl7Message` is one parsed ER7 message (the pipe-and-hat format). Mender keeps the bytes it received and builds an index into them only when you ask for a value, so parsing is cheap and reading one field does not decode the rest.

- **Version-neutral.** The same `Hl7Message` works for every version from 2.1 to 2.9.1. `message.Version` comes from MSH-12.
- **Disposable.** Buffers come from pools. Dispose a message when you are done, usually with `using`.
- **One writer at a time.** A message is edited by one thread at a time. `Freeze()` returns a read-only copy (`IReadOnlyHl7Message`) that any number of threads can read. `Clone()` returns an independent editable copy.
- **Safe to print.** `ToString()` gives only a summary such as `ADT^A01 v2.5.1 [6 segments]`, never content.

## Parse modes

| Mode | What it does | Use it for |
| --- | --- | --- |
| `Lenient` (default) | Accepts common faults (`\n` or `\r\n` terminators, junk before MSH) with warnings. Bytes are kept as received. | Inbound interfaces, where you must accept what senders send. |
| `Strict` | Structural faults are errors and the parse fails. | Validating your own output, or contract tests with a sender. |
| `Repair` | Lenient, but first normalises line endings and trims trailing whitespace and separators. Round-trips are no longer byte-exact. | Cleaning up files before storing them. |

`Hl7ParseOptions.Limits` caps message size, segments, fields and repetitions, so hostile input can't exhaust memory. A message over a limit fails with a diagnostic.

## Paths

Paths use the notation from the HL7 standard. Every index starts at 1.

| Path | Means |
| --- | --- |
| `PID-5` | Field 5 of the first PID segment (its first repetition). |
| `PID-5.1` | Component 1 of that field. |
| `PID-5.1.2` | Sub-component 2 of component 1. |
| `PID-3[2].1` | Component 1 of the second repetition of PID-3. |
| `OBX[3]-5` | Field 5 of the third OBX segment. |
| `OBX[*]-5`, `PID-3[*]` | Every OBX, or every repetition. For `GetAll` and transforms; on a write, `[*]` on a repetition replaces the whole field. |
| `PID-3[+]` | A new repetition at the end (writes only). |
| `MSH-1`, `MSH-2` | The field separator and the encoding characters. You can read them but not set them by path; use `ChangeEncodingCharacters`. |

You can also hold a segment handle (from `message.Segments`) and use paths relative to it, such as `message.Get(segment, "3.1")`. A handle stays valid while other segments are added or removed. Using the handle of a removed segment throws `Hl7StaleReferenceException`, because that is a bug in the calling code, not bad data.

Group paths such as `PATIENT_RESULT[1]/ORDER_OBSERVATION[2]/OBX[1]-5` need a typed message model and return `HL7V2-PATH-0002` on the generic message.

## Value states

HL7 has three states for a value, and mixing them up deletes data in the receiving system.

| State | On the wire | Meaning to the receiver | Written with |
| --- | --- | --- | --- |
| `Present` | `SMITH` | Here is the value. | `Set(path, "SMITH")` |
| `Empty` | nothing | Not sent. In an update, leave your copy unchanged. | `Clear(path)` |
| `Null` | `""` | Delete your copy. | `SetNull(path)` |

`Get` returns an `Hl7Value`:

- `Exists` is false when the segment or position isn't there at all.
- `State` is `Present`, `Empty` or `Null`.
- `Text` is the unescaped value; it is empty unless the state is `Present`.
- `Raw` is the escaped value as it appears on the wire.

`Set(path, "\"\"")` is refused with `HL7V2-EDIT-0003`. To send a null, call `SetNull`.

## Edits

Edits never change the received bytes. They go into an overlay, and only the fields you touched are re-encoded on output. A message you parse and write without edits comes out byte for byte the same.

- **Escaping is automatic.** `Set` takes plain text and escapes delimiters for you. `Set(path, value, EscapeMode.Raw)` writes text that is already in ER7 form, such as a whole composite `ADT^A01^ADT_A01`.
- **Results, not exceptions.** Every edit returns an `EditResult`. When `Succeeded` is false, `Diagnostic` says why and the message is unchanged. `EnsureSucceeded()` throws instead, for code where a failure is a bug. Analyzer `MENDER002` warns when you ignore a result.
- **Auto-expansion.** Writing past the end pads with empty positions: setting `PID-3[4]` when there are two repetitions creates an empty third. `EditPolicy.Strict` turns this off.
- **Structure.** `InsertSegmentAfter`, `MoveSegment`, `RemoveSegment`, `RemoveSegments`, `AppendRepetition`, `InsertRepetition` and `RemoveRepetition` change structure. MSH can't be moved or removed.
- **The change log.** `message.Changes` lists every edit: the path, the kind of change and, inside a transform, the step. It holds no values unless `ChangeLogOptions.CaptureValues` is on, and then each value passes through an `IPhiRedactor`.
- **ACKs see the original.** `OriginalHeader` keeps MSH as received, so an ACK goes back to the real sender with the real control ID even after a handler edits MSH.

## Diagnostics

Data problems are diagnostics, not exceptions. Parsing, sending, transforming and anonymising all return a `Result<T>` or a report that carries a list of `Hl7Diagnostic`:

- `Code` is stable, such as `HL7V2-PARSE-0005`. Match on codes, never on message text. The [diagnostics reference](diagnostics.md) lists every code.
- `Severity` is `Error`, `Warning` or `Information`. `IsSuccess` is false when there is a value-blocking error; warnings can come with a successful result.
- `Location` is a path or position, such as `PID-3`.
- `Message` is fixed text that never contains message content, so it is safe to log.
- `SensitiveArguments` holds the values that help debugging. Treat it as PHI.

Exceptions are kept for misuse of the API (a stale handle, a disposed message, invalid options) and for transport faults that can't be recovered.

## Patient data (PHI)

Mender is built so that the easy path does not leak patient data:

- Diagnostics, log events, trace spans and metric tags never contain values from a message.
- `Hl7Message.ToString()` is a summary, and analyzer `MENDER001` warns when a message's text is passed to a logger.
- MLLP requires TLS off loopback unless you set `AllowInsecureTransport` or `Tls = TlsMode.None` yourself.
- Transform and value-map files load only from directories you mark as trusted.
- `Mender.Hl7.Testing` gives you synthetic messages, and `Mender.Hl7.V2.Anonymisation` turns live-shaped messages into test data with a leak check. Never put a real message in a test, a sample or an issue.

## Telemetry

Mender uses one name, `Mender.Hl7` (`Hl7Telemetry.Name`), for its `ActivitySource` and its `Meter`. Add it to your OpenTelemetry setup to get spans for receiving, parsing and transforming, and metrics for parsed messages, parse errors, edits, ACKs, MLLP latency, transform duration, files processed and open connections.
