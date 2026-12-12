# Specification sources

The `hl7gen` code generator (work packages 2.1 to 2.9) imports these files to build the Spec IR. None are included yet.

| Source | Where it goes | Licence |
| --- | --- | --- |
| HL7 v2 database export (purchased from HL7 International) | `spec-sources/private/v2db/` (git-ignored, never commit) | Purchased licence; legal review before use |
| v2.xml schemas 2.5 to 2.9 | `spec-sources/v2xml/<version>/` | HL7 licence |
| v2+ StructureDefinitions | `spec-sources/v2plus/` | HL7 licence |
| terminology.hl7.org v2 tables | `spec-sources/tho/` | Public domain |

Record a SHA-256 checksum for every file in `spec-sources/checksums.txt`.
