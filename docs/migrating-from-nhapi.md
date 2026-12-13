# Migrating from nHapi

This guide is for teams moving code from nHapi to Mender. Mender is a clean-room library: it shares no code with nHapi or HAPI, and its API is different by design. The notes below describe nHapi in general terms; check the details against the nHapi version you use.

## The main differences

| Topic | nHapi (typically) | Mender |
| --- | --- | --- |
| Model | A typed class per message structure and version, built on parse. | One generic, version-neutral `Hl7Message` with lazy access. Typed models are optional packages that the core never needs. |
| Unknown or non-standard content | Can fail to parse, or land in generic segments. | Kept as received, readable by path, and written back byte for byte. |
| Bad data | Exceptions such as `HL7Exception`. | A `Result<T>` with diagnostics; exceptions only for API misuse. |
| Paths | Terser paths, with `-` between field and component and repetitions in parentheses. | `PID-5.1`, `PID-3[2].1`, `OBX[3]-5`; every index starts at 1. |
| Empty and null | Easy to confuse. | Separate states, and a literal `""` in `Set` is refused. |
| Round-trips | Re-encodes the whole message. | Untouched bytes are copied, so unchanged parts never move. |
| Transport | Usually a separate library or hand-written MLLP. | MLLP client and server, TLS, file transport and hosting in the box. |
| Runtime | Reflection-based model loading. | No reflection; works with Native AOT and trimming. |

## Step by step

1. **Parsing.** Replace the parser call and the `try`/`catch` around it with a check of the result. See [parse and check diagnostics](cookbook.md#parse-and-check-diagnostics).
2. **Reading fields.** Replace Terser or typed-property reads with `message.Get(path).Text`. Convert each path: component separators become `.`, and repetitions go in square brackets counted from 1. A Terser path such as `/PID-3(1)-1` becomes `PID-3[2].1` if your Terser counts repetitions from 0, as it usually does. Test each converted path against a sample message.
3. **Repeating segments and fields.** Replace loops over typed repetitions with `GetAll("OBX[*]-5")` or a loop over `message.Segments` with relative paths. See [segments](cookbook.md#segments).
4. **Writing fields.** Replace setter calls with `Set`, `Clear` or `SetNull`, and check the `EditResult`. Decide for each field whether an empty value means "leave unchanged" (`Clear`) or "delete" (`SetNull`). See [value states](concepts.md#value-states).
5. **New messages.** Replace the construction of typed message objects with `Hl7MessageBuilder`. See [build a message](cookbook.md#build-a-message).
6. **ACKs.** Replace ACK generation with `AckFactory.Default.Create(message, outcome)`. See [acknowledge a message](cookbook.md#acknowledge-a-message).
7. **Transport.** Replace your MLLP code with `MllpServer` and `MllpClient`, or with the hosting extensions. See [host listeners and clients](cookbook.md#host-listeners-and-clients).
8. **Bulk rewriting.** Code that rewrites many fields in the same way can often become a JSON transform. See [transform messages with JSON](cookbook.md#transform-messages-with-json).

## Checking the migration

- Run old and new code side by side on the same synthetic messages and compare the output. `Hl7Assert.RoundTripsExactly` and `Hl7Assert.MatchesGoldenFile` in `Mender.Hl7.Testing` help; see [round-trip and golden-file tests](cookbook.md#round-trip-and-golden-file-tests).
- Expect differences where nHapi re-encoded a message: Mender keeps the sender's original bytes for anything you didn't change, so fields that nHapi normalised come out exactly as received.
- Check your logging. Mender's diagnostics never contain message content, so if you used exception messages to see values, use `SensitiveArguments` in a secure debugging setup instead.
- Never use real patient messages for these comparisons. Make test data with `Mender.Hl7.V2.Anonymisation`, or use `SyntheticMessages`.
