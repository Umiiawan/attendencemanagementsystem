# Offline PostgreSQL and VC++ payload

These files are shipped inside the Windows installer and are never downloaded during customer installation.

## PostgreSQL 16.10 x64

- Source: official EnterpriseDB PostgreSQL 16.10-1 Windows x64 binaries zip
  `https://get.enterprisedb.com/postgresql/postgresql-16.10-1-windows-x64-binaries.zip`
- Local file: `postgresql-16.10-1-windows-x64-minimal.zip` (41 MB)
- SHA-256: `fd1a539d8161379fa3b338e09be50f20eb8ee6e12f6827d3916d97bcb6e28643`
- Contents: only `pgsql/bin`, `pgsql/lib` and `pgsql/share`. pgAdmin, StackBuilder, headers and documentation were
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
