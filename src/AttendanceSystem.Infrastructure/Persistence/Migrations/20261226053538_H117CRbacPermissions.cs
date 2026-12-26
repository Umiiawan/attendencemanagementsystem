using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class H117CRbacPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "legacy_role",
                table: "users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "permissions",
                table: "users",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            // Existing hr/guard accounts become User with explicit, minimal permission sets; existing
            // Admin accounts remain Admin. Unknown legacy values become deny-by-default User accounts.
            // Only converted rows receive legacy_role, so later Admin demotions are never re-promoted by Down.
            // A single guarded statement makes the mapping idempotent when replayed.
            migrationBuilder.Sql("""
UPDATE users
SET role = 'user',
    legacy_role = role,
    token_version = token_version + 1,
    permissions = CASE role
        WHEN 'hr' THEN '["dashboard.view","employees.view","employees.create","employees.edit","employees.credentials","departments.view","shifts.view","punch-policies.view","holiday-calendars.view","attendance.daily.view","attendance.monthly.view","attendance.raw.view","attendance.quarantine.view","attendance.snapshots.view","live.view","reports.view","reports.export","notifications.view"]'::jsonb
        WHEN 'guard' THEN '["dashboard.view","attendance.daily.view","attendance.monthly.view","attendance.raw.view","live.view","devices.view","reports.view","reports.export","notifications.view"]'::jsonb
        ELSE '[]'::jsonb
    END
WHERE role NOT IN ('admin', 'user');
""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restore only accounts that were converted from a legacy role and are still User.
            // New post-migration accounts and admins that were never converted have legacy_role NULL.
            migrationBuilder.Sql("UPDATE users SET role = legacy_role WHERE role = 'user' AND legacy_role IS NOT NULL AND legacy_role <> 'user';");
            migrationBuilder.DropColumn(
                name: "legacy_role",
                table: "users");

            migrationBuilder.DropColumn(
                name: "permissions",
                table: "users");
        }
    }
}
