# Security policy

## Reporting a vulnerability

Please report security issues privately through GitHub's **Report a vulnerability** button on the repository's Security tab. Do not open a public issue, and never include real patient data in a report: use synthetic messages from `Mender.Hl7.Testing`.

We aim to acknowledge reports within five working days and to agree a fix and disclosure date with you.

## Supported versions

Until 1.0, only the latest commit on `main` gets fixes.

## Design

The [threat model](docs/security/threat-model.md) describes the trust boundaries, the controls in the library and what deployers must do. See also [data protection and the DSPT](docs/security/data-protection.md) and the [clinical safety hazard log template](docs/safety/hazard-log.md).
