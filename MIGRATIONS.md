# Database migrations and first administrator

The checked-in migrations define the EF Core database schema. API and Worker startup never apply migrations automatically. Keep that separation so a release cannot unexpectedly alter the production database.

## New installation

1. Create an empty PostgreSQL database and a least-privilege application login.
2. Configure `ConnectionStrings__Default` in the protected environment used for the Setup CLI.
3. From the solution root, run `dotnet run --project tools/AttendanceSystem.Setup -- database-status`, then `dotnet run --project tools/AttendanceSystem.Setup -- migrate`. Then run `dotnet run --project tools/AttendanceSystem.Setup -- configure-defaults` to create the installation time zone, default punch policy, default shift and default department. `configure-defaults` is idempotent and never creates users.
4. Run `dotnet run --project tools/AttendanceSystem.Setup -- installation-status` and confirm the database is initialized and has no pending migrations.
5. Provision the owner activation credential interactively (software owner only): `dotnet run --project tools/AttendanceSystem.Setup -- owner-credential set`. The command prompts twice, requires at least 24 characters, and writes only a BCrypt hash. Never pass the credential on the command line or send it to the customer.
6. Open the application's `/onboarding` page on the server. The owner activates the six-month subscription, the customer creates the one-time administrator account, and company setup follows. Public signup closes permanently after the first administrator exists.
7. Confirm login through the API. The administrator password must meet the 12+ character policy.

The legacy `admin-bootstrap` command remains available for repair/offline recovery when browser onboarding cannot be used: set a one-time `ATTENDANCE_BOOTSTRAP_SECRET` of at least 32 UTF-8 bytes, run `AttendanceSystem.Setup.exe admin-bootstrap`, type the secret, name, username and password at the prompts, then remove the secret from the environment. It is no longer the primary first-installation path.

Bootstrap and browser onboarding are serialized by PostgreSQL advisory locks and are permitted only once. The current user model has no email field; bootstrap therefore collects name and username only. Supported roles are the existing `admin`, `hr`, and `guard` string values.

## Migrations 7 and 8

- Migration 7 (`SprintECommercialLicense`) added signed-license product name and validity start.
- Migration 8 (`SprintFOwnerSubscription`) adds `subscriptions` and `subscription_events`. It is additive and does
  not modify or reset an existing signed license or customer data. Re-running migrations or upgrading the
  application leaves the subscription period unchanged.

## Phase 1 migration notes

Migration `20261207164153_Phase1CoreBackend` is additive: new nullable/defaulted columns, two new tables
(`app_settings`, `unmatched_device_events`) and new indexes. Legacy `attendance_logs` keep
`event_key = NULL` and are excluded from the partial unique index `idx_att_logs_device_event`; existing
duplicate punches are preserved as evidence and are never deleted by the migration.

Three unique indexes are created over existing data (shift name, access-level name, device IP+port). Run the
read-only duplicate checks documented in `docs/phase1-completion.md` before upgrading a live installation.
If duplicates exist, the migration fails before changing data — resolve them with the data owner, back up,
then re-run.

## Upgrades

1. Stop application writes or schedule a maintenance window.
2. Take and verify a PostgreSQL backup.
3. Deploy the matching Setup CLI and application release. Configure the CLI with the production connection string through a secret provider.
4. Run `AttendanceSystem.Setup.exe database-status` and review the pending migration IDs.
5. Run `AttendanceSystem.Setup.exe migrate`; check the exit code and run `database-status` again.
6. Start API and Worker, check `/health`, logs, login and key read/write workflows.

The migration command deliberately refuses to apply migrations to a database containing user tables but lacking EF migration history. This prevents treating the supplied schema document or an unknown legacy schema as equivalent to the current EF model. For such databases, take a verified backup, compare every table/index/constraint to the migration snapshot, prepare a reviewed baseline plan, rehearse on a restored copy, and only then establish migration history. The CLI does not perform this baseline automatically.

To add schema changes, update EF mappings, create a new migration with the .NET 8 EF tooling, inspect both `Up` and `Down`, test it against a fresh PostgreSQL database and a restored upgrade copy, and commit the migration with the application change. Never edit an already deployed migration.
