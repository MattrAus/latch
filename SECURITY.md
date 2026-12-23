# Security

Please do **not** open a public GitHub issue for a suspected vulnerability.

## Report a vulnerability

Use GitHub’s private vulnerability reporting for this repository:

[Report a vulnerability](https://github.com/MattrAus/latch/security/advisories/new)

If that form is unavailable, open a [GitHub Issue](https://github.com/MattrAus/latch/issues) that only asks for a private contact path. Do not include exploit details, tokens, or personal data in a public issue.

Include:

- Latch version and whether the process was elevated
- Windows version
- A short description of the impact
- Steps to reproduce, if you have them

## What to expect

Latch is maintained as a personal open-source project. Reports are reviewed as soon as practical. Please give a reasonable window to ship a fix before any public disclosure.

## Scope notes

- Release installers are currently unsigned.
- Anonymous usage stats are opt-in. The ingest token baked into a desktop build is a noise filter, not a client secret. The telemetry Worker still requires that token, rate limits, and schema checks.
- Always-run-as-admin registers a per-user `LatchStartup` logon task that launches `%LocalAppData%\Latch`. That folder is writable by the signed-in user.
