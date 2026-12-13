# Spec IR

The Spec IR is the checked-in, normalised HL7 v2 specification metadata that every generated model comes from (design section 12, ADR-003 and ADR-004). It is built by the `hl7gen` tool in `tools/Mender.Hl7.CodeGen` from the sources in `spec-sources/`.

- One file per HL7 version, named after it: `2.5.1.json`. None are committed yet; the importers (WP-2.2 to 2.4) create them.
- The format is described by [schema/spec-ir.schema.json](schema/spec-ir.schema.json) (`schemaVersion` 1).
- Files are written in canonical order (items by id, fields by sequence, `\n` line ends), so regenerating unchanged sources gives identical files. Never edit them by hand; change the importer or the source and regenerate.
- Every item cites the sources it came from and carries a lineage key, which `Model.Common` uses to align fields across versions.
- Check files with `dotnet run --project tools/Mender.Hl7.CodeGen -- validate-ir spec-ir`. Problems are reported as `HL7GEN-IR-nnnn` diagnostics with a location such as `segments[PID].fields[3]`.
- Licensing: HL7 keeps copyright of the standard. Before committing IR built from the HL7 v2 database, follow the licensing note in design section 12 (keep codes, names and structure; strip long descriptive text unless covered by a membership).
