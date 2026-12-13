# Specification sources

The `hl7gen` code generator (work packages 2.1 to 2.9) imports these files to build the Spec IR.

| Source | Where it goes | Committed? | Licence |
| --- | --- | --- | --- |
| HL7 v2 database export (purchased from HL7 International) | `spec-sources/private/v2db/` | No (git-ignored, never commit) | Purchased licence; legal review before use |
| v2.xml schemas 2.5 to 2.9 | `spec-sources/v2xml/<version>/` | No (git-ignored, kept local) | HL7 licence |
| v2+ StructureDefinitions | `spec-sources/v2plus/` | No (git-ignored, kept local) | HL7 licence |
| terminology.hl7.org (THO) v2 tables | `spec-sources/tho/` | Yes | CC0 (public domain) |

Only public-domain sources are committed. HL7-licensed files stay on the machine that runs the importer; only the normalised IR built from them is committed, after the licensing check in design section 12 (decision of 2026-12-13).

Every committed file has a SHA-256 line in [checksums.txt](checksums.txt) (`sha256sum` format, paths relative to this folder). A test checks them, and `.gitattributes` keeps the bytes exact. After updating a source, regenerate the lines for it:

```bash
cd spec-sources && (find tho -type f -name '*.xml' | LC_ALL=C sort | xargs sha256sum) > checksums.txt
```

## THO v2 tables

- **From:** HL7's UTG repository, `input/sourceOfTruth/v2/` (`v2-tables.xml` and `codeSystems/`). The commit is in [tho/release.txt](tho/release.txt), which `hl7gen import-tho` records as the IR source's release.
- **Update:** `git clone --depth 1 https://github.com/HL7/UTG`, copy the two items over `tho/`, update `release.txt` and the checksums, then run `dotnet run --project tools/Mender.Hl7.CodeGen -- import-tho spec-sources/tho <output-folder>`.
- **Imported:** table number, name and type, and each value's code, display text and deprecation. Definitions and comments are not imported.
