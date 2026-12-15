# Diagnostics reference

Every diagnostic has a stable code. Match on the code, not on the message text, which may be reworded. Messages are fixed text and never contain message content; values that help debugging are in `SensitiveArguments` and must be treated as patient data. See [Concepts](concepts.md#diagnostics) for how results and diagnostics fit together.

A test in `tests/Mender.Hl7.Docs.Tests` fails if a code in the library is missing from this page.

## Parsing (`Mender.Hl7.V2`)

Warnings come with a successful parse. Errors fail it, except where the table says the segment is kept.

| Code | Severity | Meaning | What to do |
| --- | --- | --- | --- |
| `HL7V2-PARSE-0001` | Error | The input is empty. | Check the sender or the file. |
| `HL7V2-PARSE-0002` | Error | No MSH segment, the message does not start with MSH, or segments came before the first MSH. | Check that the input is HL7 v2 ER7. |
| `HL7V2-PARSE-0003` | Error | MSH is too short to hold its delimiters, or MSH-1 and MSH-2 are not valid delimiters. | The sender's MSH is malformed. |
| `HL7V2-PARSE-0004` | Error or warning | A segment ID is not three upper-case letters or digits. In lenient mode the segment is kept but can't be addressed by path. | Ask the sender to fix the segment. |
| `HL7V2-PARSE-0005` | Warning | Segments ended with LF or CRLF instead of CR. Output uses CR. | Usually harmless; use strict mode to refuse it. |
| `HL7V2-PARSE-0006` | Error | The message is larger than `ParserLimits.MaxMessageLength`. | Raise the limit if the message is genuine. |
| `HL7V2-PARSE-0007` | Error | The message has more segments than `ParserLimits.MaxSegments`. | Raise the limit if the message is genuine. |
| `HL7V2-PARSE-0008` | Error | A segment has more fields than `ParserLimits.MaxFieldsPerSegment`. | Raise the limit if the message is genuine. |
| `HL7V2-PARSE-0009` | Warning | MSH-12 is empty, so the version is unknown. | Set `Hl7ParseOptions.DefaultVersion` if the sender never fills it in. |
| `HL7V2-PARSE-0010` | Warning | MSH-18 names a character set that is unknown or not registered; the default encoding was used. | Register an encoding, or set `DefaultEncoding`. |
| `HL7V2-PARSE-0011` | Warning | Whitespace or other content before MSH was skipped. | Usually harmless. |
| `HL7V2-PARSE-0012` | Warning | Batch envelope segments (FHS, BHS) before MSH were skipped. | Use `ParseBatchAsync` for batch files. |
| `HL7V2-PARSE-0013` | Warning or error | A segment ID is not followed by the field separator. | Ask the sender to fix the segment. |
| `HL7V2-PARSE-0014` | Information | MSH-12 names a version with no typed model; the generic model is used. | Nothing, unless you need typed access. |

## Paths (`Mender.Hl7.V2`)

| Code | Severity | Meaning | What to do |
| --- | --- | --- | --- |
| `HL7V2-PATH-0001` | Error | The path does not parse. | Check it against [paths](concepts.md#paths). |
| `HL7V2-PATH-0002` | Error | Group paths need a typed message model. | Use a segment path such as `OBX[2]-5`, or a typed model. |

## Edits (`Mender.Hl7.V2`)

A rejected edit leaves the message unchanged.

| Code | Severity | Meaning | What to do |
| --- | --- | --- | --- |
| `HL7V2-EDIT-0001` | Error | The segment does not exist in this message. | Add the segment first, or check the occurrence index. |
| `HL7V2-EDIT-0002` | Error | MSH-1 and MSH-2 can't be set by path. | Call `ChangeEncodingCharacters`. |
| `HL7V2-EDIT-0003` | Error | `Set` was given the literal text `""`, which would delete the receiver's value. | Call `SetNull` if you mean HL7 null. |
| `HL7V2-EDIT-0004` | Error | The position does not exist and auto-expansion is off. | Create the repetition or segment first, or use a lenient `EditPolicy`. |
| `HL7V2-EDIT-0005` | Error | A raw value holds separators that are not allowed at this level of the path. | Write each part separately, or use plain text. |
| `HL7V2-EDIT-0006` | Error | `[*]` on a segment is allowed only in reads and transforms. | Loop over `message.Segments`, or use a transform. |
| `HL7V2-EDIT-0007` | Error | MSH can't be moved or removed. | |
| `HL7V2-EDIT-0008` | Error | The segment ID given for a new segment is not valid. | Use three upper-case letters or digits. |
| `HL7V2-EDIT-0009` | Error | The field would have more repetitions than the limit. | |
| `HL7V2-EDIT-0010` | Error | The new encoding characters are not a valid set. | Use five distinct, non-alphanumeric characters. |
| `HL7V2-EDIT-0011` | Error | The repetition index is out of range. | |
| `HL7V2-EDIT-0012` | Error | The operation needs a field path, without repetition or component, such as `PID-3`. | |
| `HL7V2-EDIT-0013` | Error | The field, component or subcomponent position is past the limits (`ParserLimits.MaxFieldsPerSegment`, `MaxComponents`). | Check the path, or raise the limit. |

## MLLP client (`Mender.Hl7.Transport.Mllp`)

| Code | Meaning | What to do |
| --- | --- | --- |
| `MLLP-0001` | The message could not be sent after retrying. It was not delivered. | Safe to resend later. |
| `MLLP-0002` | The connection failed after the message was sent. It may have been delivered. | Check with the receiver before resending, or accept a possible duplicate. |
| `MLLP-0003` | The circuit breaker is open after repeated failures; nothing was sent. | Wait for the break to end; check the receiver. |
| `MLLP-0004` | MSA-2 of the ACK does not match MSH-10 of the message. | The receiver is answering the wrong message; raise it with them. |
| `MLLP-0005` | The ACK could not be parsed. | The receiver's ACK is malformed. |

## File transport (`Mender.Hl7.Transport.File`)

These codes are written to the `.errors.txt` file beside a file moved to the error folder.

| Code | Meaning |
| --- | --- |
| `HL7-FILE-0001` | The file is larger than `FileListenerOptions.MaxFileBytes`. |
| `HL7-FILE-0002` | The file holds no message. |
| `HL7-FILE-0003` | The handler threw; the message was treated as an error. |
| `HL7-FILE-0004` | The handler returned an error or a rejection. |

## Transforms (`Mender.Hl7.V2.Transform`)

Codes 0001 to 0013 come from compiling a definition, so they show up at startup. Codes 0101 to 0108 come from applying a transform to a message; a rejection rolls the message back. Codes 0201 to 0204 come from value map files.

| Code | Meaning |
| --- | --- |
| `HL7V2-XFRM-0001` | The definition is not valid JSON. |
| `HL7V2-XFRM-0002` | The definition is larger than `TransformCompilerOptions.MaxDefinitionBytes`. |
| `HL7V2-XFRM-0003` | The file is outside every directory in `TransformCompilerOptions.TrustedDirectories`. |
| `HL7V2-XFRM-0004` | A required property is missing. |
| `HL7V2-XFRM-0005` | A property is not part of the schema. |
| `HL7V2-XFRM-0006` | A property has the wrong JSON type or an invalid value. |
| `HL7V2-XFRM-0007` | A step has an unknown kind. |
| `HL7V2-XFRM-0008` | A path or segment reference does not parse, or is not allowed where it is used. |
| `HL7V2-XFRM-0009` | A `when` condition does not parse. |
| `HL7V2-XFRM-0010` | A regular expression is invalid, or uses a construct that non-backtracking mode does not support (lookarounds, backreferences), or nests repetitions whose counts multiply past 300, such as `(.{1,999}){4}`. |
| `HL7V2-XFRM-0011` | A `custom` step names a step that is not registered. |
| `HL7V2-XFRM-0012` | A `map` step names a value map that is not registered. |
| `HL7V2-XFRM-0013` | `forEach` steps are nested more deeply than `TransformCompilerOptions.MaxNesting`. |
| `HL7V2-XFRM-0101` | An edit made by a step was rejected; the message was rolled back. |
| `HL7V2-XFRM-0102` | A step in a strict transform found nothing to change. |
| `HL7V2-XFRM-0103` | The transform ran more operations than its budget allows. |
| `HL7V2-XFRM-0104` | The transform ran longer than its time budget. |
| `HL7V2-XFRM-0105` | A regular expression timed out. |
| `HL7V2-XFRM-0106` | A custom step reported a failure. |
| `HL7V2-XFRM-0107` | The message's version or type is not in the transform's `appliesTo`; nothing was changed. |
| `HL7V2-XFRM-0108` | A `map` step with `onMissing: reject` found a value that is not in its table. |
| `HL7V2-XFRM-0109` | The run wrote more characters into the message than `TransformBudget.MaxWrittenCharacters` (default 4 Mi) allows, for example a `replace` that doubles a value in a loop. |
| `HL7V2-XFRM-0201` | A value map file is not valid CSV, or a row has too few columns. |
| `HL7V2-XFRM-0202` | A key appears on more than one row of a value map file. |
| `HL7V2-XFRM-0203` | A value map file is larger than its configured limit. |
| `HL7V2-XFRM-0204` | A value map file could not be read on reload; the previous table stays in use. |

## Anonymisation (`Mender.Hl7.V2.Anonymisation`)

| Code | Meaning |
| --- | --- |
| `HL7V2-ANON-0001` | The leak check found an original identifier still in the message. The message was rolled back; never send it on. |
| `HL7V2-ANON-0002` | A date rule met a value that is not an HL7 date; the value was cleared instead. |
| `HL7V2-ANON-0003` | The message has no patient identifier, so dates were shifted by the key's fallback offset. |
| `HL7V2-ANON-0004` | A postcode rule met a value that is not a UK postcode; the value was cleared instead. |
| `HL7V2-ANON-0005` | An edit made by a rule failed; the message was rolled back. |

## Analyzers

These are build warnings from the analyzer shipped inside `Mender.Hl7.V2`, not runtime diagnostics.

| ID | Meaning |
| --- | --- |
| `MENDER001` | A message's content is passed to a logger. Log the message type and control ID instead. |
| `MENDER002` | The `EditResult` of an edit that can be rejected is ignored. Check `Succeeded` or call `EnsureSucceeded()`. |
