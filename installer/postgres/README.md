# Offline PostgreSQL and VC++ payload

These files are shipped inside the Windows installer and are never downloaded during customer installation.

## PostgreSQL 16.16 x64

- Source: official EnterpriseDB PostgreSQL 16.16-1 Windows x64 binaries zip
  `https://get.enterprisedb.com/postgresql/postgresql-16.16-1-windows-x64-binaries.zip`
- Local file: `postgresql-16.16-1-windows-x64-minimal.zip` (44 MB)
- SHA-256: `d0d2a5f8eb5f001936cdb70a961da03664c53576656bb4b40ef831765bd900a7`
- Selection: PostgreSQL 16.16 is the current supported minor release for the 16.x line as published by the PostgreSQL Global Development Group on 22 December 2026. The prior 16.10 payload is superseded and must not be shipped; it remains in the repository only as historical build input.
- Contents: only `pgsql/bin`, `pgsql/lib` and `pgsql/share`. The payload includes `pg_dump.exe` and `pg_restore.exe` required for pre-upgrade and scheduled backups. pgAdmin, StackBuilder, headers and documentation were
  removed to reduce the installer size. The required `initdb.exe`, `pg_ctl.exe`, `psql.exe`, `postgres.exe`,
  runtime DLLs, timezone data and SQL share files remain.
- License: PostgreSQL License (included in `THIRD-PARTY-NOTICES.md`).

## Microsoft Visual C++ 2015-2022 x64 runtime

- Source: `https://aka.ms/vs/17/release/vc_redist.x64.exe`
- Local file: `VC_redist.x64.exe` (24 MB)
- SHA-256: `cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b`
- Installed offline by the installer helper; no internet access is used.
- License: Microsoft redistributable terms (link included in `THIRD-PARTY-NOTICES.md`).

Do not replace these files without updating the SHA-256 checks in
`docs/windows-installer-build.md` and `.github/workflows/windows-installer.yml`.
