# Reporting a security or privacy issue

Use [Report a vulnerability](https://github.com/gregorymohacsi/moneywork/security/advisories/new) for a private report. Describe the affected release, the impact and steps to reproduce with fictional data. Do not post sensitive details to a public issue.

Keep money files, backups, statements, tokens, private paths and personal screenshots out of reports. Test fixes on a fresh demo or practice file.

## Backup protection

New desktop backups offer password protection by default. The MWCRYPT1 envelope uses Argon2id (64 MiB, three passes, one lane) to derive a key from a password and a fresh 16-byte salt. AES-256-GCM authenticates the versioned header and encrypts the complete backup payload with a fresh 12-byte nonce. The engine reads the password on standard input. Scheduled protection uses Windows DPAPI for the current user to remember the password locally. Keep a separate copy for recovery on another device.

Working SQLite files, restored copies, exports, old plain backups and desktop preferences remain readable to users with filesystem access. Screen privacy only masks the main window. Keep other windows closed during a screen share. See [backup and recovery](docs/getting-started.md#protect-your-records-and-update-safely).

The current public release is the maintenance target. Keep a backup before upgrading.
