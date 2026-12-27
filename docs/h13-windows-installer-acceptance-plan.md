# H13 — Windows x64 installer acceptance ledger

**PARTIAL — authorized 2026-12-27; implementation candidate, no Windows compilation or runtime acceptance.** Branch `feature/smart-device-discovery`, verified baseline `b8fb712d7a3d5d1447d74deb2f2e7c4d3f85db2e`. Existing H12 receipts and unrelated local files preserved. H12.3 verified scope 14/14 suites (168 current-source + 33 historical observations); H12 deployment still PARTIAL. No live DB, licensing activation, commit, push, merge, release or H14.

## Implemented candidate scope

- Extend Inno Setup and existing PowerShell: single x64 `AAA Safety & Security Setup.exe`, original AAA branding/icon and shortcuts, default Program Files for new installations, saved installation paths on upgrades, launch selected after successful installation, existing service-based launcher (no duplicate API/Worker). Local PostgreSQL 16.16 self-contained payload and VC++ runtime; existing installer-managed cluster reused; unrelated PostgreSQL instances not adopted, reset or overwritten. API/Worker automatic service startup and health checks retained. Existing port checks fail safely for conflicts; fresh install chooses free ports. LAN task unchecked; loopback default, explicit Domain/Private LocalSubnet rule, remove prior rule when LAN disabled. Remote signup remains disabled.
- H12 integrity required in API and Worker config, fixed protected key/seal paths, no automatic re-enrollment or key replacement; custom crypto paths require owner-reviewed migration. Existing six-month term, seven-day grace and Admin-only controls unchanged. Owner-only interactive enrollment retained outside customer payload. Installer provisions fresh machine-specific backup key and validates existing key; existing databases without key blocked before replacement and migration. External custody remains an owner action, not something the installer can establish automatically.
- Existing upgrade path creates a unique private pg_dump, verifies list and full decode, uses existing H12 authenticated container for database-only encrypted archive, authenticates round trip and rechecks checksum/authentication before migrations. Plaintext staging removed on handled failure/success; power loss and SSD remanence not covered. No automatic destructive rollback; failed post-configuration/migration install stops API/Worker for owner-guided recovery. Media/key/config remain in ProgramData; full off-host recovery requires separate protected copy. Existing plaintext legacy backups retained, never silently deleted. Actual install failure/upgrade/uninstall semantics remain unverified.
- Protect-path helper replaces allow ACEs rather than adding grants to inherited/explicit foreign access; rejects reparse points; restores required service-specific permissions, read-only nonsecret URL for ordinary users. NTFS inheritance/ownership, existing file children, service identities and nonprivileged denial must be tested on Windows. Existing LocalSystem fallback remains a deployment risk to evaluate; unsupported custom/third-party PostgreSQL instances are not configured by this installer.

## Windows build (candidate only)

On Windows 10/11 x64 disposable build VM: install the existing Inno Setup **6** compiler (record exact version/licence; no purchase authorized), .NET SDK 8.0.134 via global.json, Node 20, and Git; restore build dependencies. Build can require internet; customer installation must not. Transfer reviewed source, existing payloads and a **synthetic** owner verifier created using the owner-only Setup command (never real owner secrets). Run from repository root in elevated PowerShell:

```powershell
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\synthetic-owner.hash'
& .\installer\build-installer.ps1
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& .\installer\windows\Test-H13UpgradeBackup.ps1 -SetupExe '.\publish\setup\AttendanceSystem.Setup.exe'
Get-FileHash -LiteralPath '.\release\customer\AAA Safety & Security Setup.exe' -Algorithm SHA256
```

Expected files: `release/customer/AAA Safety & Security Setup.exe`, `build-manifest.json`, `SHA256SUMS.txt`. Build rejects missing/incorrect payload hashes and records version, source commit/dirty status, SHA-256, dependency versions and unsigned status. **No executable or installer checksum generated on macOS.** Candidate is unsigned; Windows SmartScreen/administrator approval may appear; do not disable those safeguards. Sign only with an approved certificate and recompute checksums after signing. Existing `windows-installer` workflow has `h13_build_only` (default true) for candidate build and synthetic check without repeating H12; synthetic verifier secret required. It is not dispatched. Existing release approval job explicitly blocked pending H13 manual gates. Older GitHub unattended acceptance cannot satisfy owner-only enrollment and must not publish an approved artifact.

## Owner-controlled enrollment and key custody (disposable VM first)

Build a separate vendor-only Setup tool to a protected external directory, **not** `publish/` or the customer installer:

```powershell
dotnet publish tools/AttendanceSystem.Setup -c Release -r win-x64 --self-contained true -o C:\secure\owner-setup
```

After successful candidate installation, in an elevated interactive console (owner present; synthetic claims only for rehearsal):

```powershell
Stop-Service AttendanceSystemWorker,AttendanceSystemApi
$env:DOTNET_ENVIRONMENT = 'Production'
Push-Location "$env:ProgramData\AttendanceSystem\config"
& C:\secure\owner-setup\AttendanceSystem.Setup.exe license-integrity enroll --confirm-reviewed-claims
if ($LASTEXITCODE -ne 0) { throw 'Enrollment failed; leave services stopped and contact owner' }
Pop-Location
Start-Service AttendanceSystemApi,AttendanceSystemWorker
```

Enter the owner credential only at masked prompt. Review existing claims independently before enrollment; never enroll again if marker/key/seal exist. Then activate via localhost browser and create Admin using synthetic credentials in acceptance. Owner retains separate protected external copies of `secrets\backup-encryption.key`, `secrets\license-integrity\integrity.key` and latest `integrity.seal`, plus config/device key and approved recovery inventory separately from encrypted data archives; use owner-controlled encrypted external media/vault, verify recoverability and document custody without recording key bytes. Key stays locally for normal backup operations; external copy must not reside solely on client HDD. Never copy secrets into customer package or diagnostics.

Legacy upgrade: before installing, determine whether an existing backup recovery key exists (including custom path), recover it rather than replace it. Only for a verified never-provisioned legacy installation, owner uses the separate tool with `Backup__EncryptionKeyPath` set to the managed absolute key path and `backup-key create --confirm-new-key` from an elevated console; retain external copy and run `backup-key check`. Take and test an independently protected DB/media/config/seal snapshot and retain previous installer before replacing binaries. If legacy claims already enrolled, recover original key/seal and do not enroll again. If not enrolled, review and enroll after upgrade. Failed upgrade: keep API/Worker stopped, preserve candidate and previous binaries/config/archives, owner selects compatible previous version and rehearses authenticated restore on a disposable host before any client rollback; never blindly run older migrations against newer schema. No automated full rollback or complete host recovery claim.

## Required actual Windows acceptance (all pending)

| Gate | Required evidence |
|---|---|
| Artifact | Exact source, pinned build tools, dependency rights/notices, SHA-256, signature status, no private material or data. Build candidate on Windows. |
| Fresh offline | Disconnect network before install; synthetic verifier only; record install log/stages, PG/API/Worker Running and health, local URL, ordinary-user desktop/Start menu launch, no duplicate processes, occupied-port scenario, no public bind/firewall by default. |
| Reboot | Reboot disconnected; confirm all three auto-start, API health, attendance data and launcher. |
| Owner | Separate interactive enrollment, external recovery-key custody, initial Admin, authorized six-month activation/renewal, seven-day grace, expired reports, User license denial, seal/clock/machine/recovery handling; no live license. |
| ACL | Inspect actual NTFS owner/DACL of ProgramData and descendants (including existing explicit child ACEs, DB, app configs, backup/staging, keys/seal and Program Files binaries), service SID access and standard-user denial; only harmless install URL readable. No arbitrary path/reparse access. |
| Recovery | Run H13 synthetic archive check, actual encrypted DB/media backup, copied key authenticated restore on new disposable host, compare synthetic rows/totals/media; damaged/wrong/missing key and interrupted migration/storage failures; no unsafe license reseal. Measure agreed RPO/RTO. |
| Upgrade | Existing representative install, prior protected snapshot, unique authenticated pre-migration backup, injected backup failure (no migration), preserve employees/punches/devices/photos/config/license, repeat repair, rollback rehearsal, no silent post-failure service start. |
| Uninstall | Preserve ProgramData/db/photos/secrets/archives, remove owned services/shortcuts/firewall only; reinstall and recover without deleting data. |
| Client scope | Actual Windows desktop exports, contracted physical devices/reconnect, approved scale/operational recovery, owner residual risk decisions. |

Manual synthetic harness (destructive **only on a confirmed disposable Windows VM**, never production; requires dedicated synthetic TEST_OWNER_CREDENTIAL and TEST_OWNER_CREDENTIAL_HASH in process environment, no logged secrets): `& .\installer\windows\Test-AttendanceSystemInstaller.ps1 -Installer '.\release\customer\AAA Safety & Security Setup.exe' -ManualOwnerSetupExe 'C:\secure\owner-setup\AttendanceSystem.Setup.exe' -ConfirmDisposableVm`. Owner enters synthetic credential interactively at enrollment. Automated test does not substitute for reboot, external recovery, NTFS denial or client acceptance. Older unattended workflow is intentionally blocked at the H13 enrollment prerequisite.

## Redistribution review and blockers

- PostgreSQL License permits redistribution with notices (https://www.postgresql.org/about/licence/). Existing 16.16 trimmed zip verified by SHA-256; archive has no obvious license/notice entries in ZIP listing. PostgreSQL license retained in THIRD-PARTY-NOTICES.md; must compare the official full distribution notices for bundled third-party DLLs and include all applicable notices before distribution.
- Microsoft VC++ redistribution is subject to licensed Visual Studio user/redistributable terms (https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files). Unmodified official installer hash matches; confirm owner eligibility and applicable license before release. Windows .NET product/runtime packs use applicable .NET Library License and third-party notices (https://github.com/dotnet/core/blob/main/license-information.md); verify packaged runtime/Skia and other dependency notices on actual publish output. Inno commercial users are requested to purchase a license; source terms allow commercial use subject to conditions (https://jrsoftware.org/inno-setup, https://github.com/jrsoftware/issrc/blob/main/license.txt). Confirm exact installed version/terms, no paid purchase approved. Rights not fully cleared by hash matching.
- Delivery blockers: Windows compiler/runtime acceptance, ACL/isolation proof, actual encrypted upgrade/restore/reboot/uninstall, off-host recovery key and seal custody, owner enrollment and legacy reconciliation, full rollback/host recovery, dependency notices/rights, physical LAN reconnect and contracted device scope, agreed operational risk targets. Existing H12 evidence preserved, not unrestricted production readiness.

## Focused macOS evidence

- Verified branch/HEAD. Customer Setup pinned .NET 8.0.134 compilation: 0 errors, three pre-existing photo async warnings (`.config/logs/h13/setup-build-pinned.log`). Default Homebrew dotnet lacked SDK 8; pinned path recovered. All installer PowerShell parsed using pwsh; both changed workflow YAML files parsed successfully using Ruby Psych. Branding and seven ICO sizes PASS; manifest integrity (9 assertions) PASS; configuration-recovery (8 assertions) PASS. PostgreSQL SHA-256 `d0d2a5f8eb5f001936cdb70a961da03664c53576656bb4b40ef831765bd900a7` and VC++ SHA-256 `cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b` match existing inventory. New archive CLI macOS synthetic probe stalled before key creation; cancelled exit 130, no acceptance claim. Retained focused Windows archive check (no DB) in CI and local instructions; not executed here. No H12 regression rerun.

## H13.1 — secure candidate build and checkpoint (2026-12-27)

**PARTIAL.** Baseline and branch reverified; prior H12 receipts and H13 9/9 installer-integrity, 8/8 configuration-recovery and branding evidence retained. PostgreSQL and VC++ payload SHA-256 match the pinned inventory. Source confirms offline payload extraction, loopback health probes, existing-cluster protection, automatic services, recovery-key provisioning, authenticated pre-migration archive and protected configuration; this is source review, not Windows service/ACL/runtime acceptance. The correct current Debug Setup CLI synthetic key-create command timed out at 30 seconds in the managed Mac environment before writing a key (protected probe log under `.config/logs/h13/h131-*`). An earlier attempt used the stale Release DLL and is not evidence. Do not infer a cryptographic defect or PASS. Local isolated probe: `/opt/homebrew/opt/dotnet@8/bin/dotnet build tools/AttendanceSystem.Setup -c Debug --no-restore -m:1 -p:DefineConstants=CUSTOMER_BUILD && python3 .config/h131/encryption-probe.py`. Windows CI still requires all eight command outcomes, non-overwrite, tamper rejection and missing-key non-replacement.

Candidate dispatch now requires the exact reviewed SHA, verifies clean checkout, records workflow run ID/attempt and actual Inno/VC++ file versions, validates actual artifact bytes/hash and both checksum entries, and excludes production owner verifier and vendor metadata from the synthetic candidate. Existing Windows-compatible PowerShell 5.1/7 gates retained. Customer package/release approval not run for candidate. Available dependency notices now collected verbatim from resolved NuGet/npm packages and published runtimes into installed Docs/DependencyNotices; local collector smoke on current Mac Setup dependency graph and frontend lock: 91 entries, 70 with local notice files, 21 unresolved (not the Windows inventory). Windows .NET product distribution terms corrected; PostgreSQL notice copyright updated; upstream terms reviewed (PostgreSQL License, Microsoft VC++ redistributable terms, .NET Library License, Inno Setup terms). The trimmed PostgreSQL archive has no identifiable license/notice entries and includes third-party DLLs (including OpenSSL, ICU, wxWidgets, libxml2, libiconv, gettext, zlib and LZ4); obtain exact matching original distribution notices and confirm rights, including Microsoft Visual Studio entitlement, before external distribution. No purchase or release authorized. Exact VC++/Inno versions will be recorded by Windows build.

Git metadata is managed read-only and GitHub API DNS is unavailable; no commit, push, workflow run, artifact size or SHA-256 claimed. Reviewed-content manifest and resumable fail-closed local checkpoint script under ignored `.config/h131/`; validate staged and committed blobs, exclude all changed screenshots and bytecode, verify remote before staging and after push. Local: `python3 .config/h131/checkpoint.py`. After successful checkpoint:

```bash
SHA=$(git rev-parse HEAD)
gh workflow run windows-installer.yml --ref feature/smart-device-discovery -f h13_build_only=true -f expected_commit="$SHA"
gh run list --workflow windows-installer.yml --branch feature/smart-device-discovery --commit "$SHA" --limit 5
```

Select the exact matching run ID, then `gh run watch RUN_ID --exit-status` and `gh run download RUN_ID -n AttendanceSystem-Installer -D .config/h131/candidate-RUN_ID`. Check `shasum -a 256 -c SHA256SUMS.txt` inside the downloaded directory and compare build-manifest source/run/bytes against exact HEAD and run. Synthetic TEST_OWNER_CREDENTIAL_HASH required; never substitute production credentials. See the mandatory actual Windows acceptance checklist above. All owner custody, dependency redistribution, actual offline/reboot, ACL, recovery, licensing, upgrade/uninstall and physical scope gates remain pending.
