using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase1CoreBackend : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_attendance_logs_device_id",
                table: "attendance_logs");

            migrationBuilder.RenameIndex(
                name: "IX_attendance_punch_pairs_summary_id",
                table: "attendance_punch_pairs",
                newName: "idx_att_pairs_summary");

            migrationBuilder.AddColumn<int>(
                name: "break_minutes",
                table: "shifts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "half_day_threshold_minutes",
                table: "shifts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "holiday_calendar_id",
                table: "shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "shifts",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "working_days",
                table: "shifts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "punch_policy_id",
                table: "employees",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sync_cursor",
                table: "devices",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_punch_policy_id",
                table: "departments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "departments",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "event_key",
                table: "attendance_logs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "app_settings",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_app_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "unmatched_device_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    employee_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    punch_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    verification_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    door_id = table.Column<Guid>(type: "uuid", nullable: true),
                    raw_payload = table.Column<string>(type: "jsonb", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_employee_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unmatched_device_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_unmatched_device_events_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_unmatched_device_events_employees_resolved_employee_id",
                        column: x => x.resolved_employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_shifts_holiday_calendar_id",
                table: "shifts",
                column: "holiday_calendar_id");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_name",
                table: "shifts",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_employees_punch_policy_id",
                table: "employees",
                column: "punch_policy_id");

            migrationBuilder.CreateIndex(
                name: "IX_devices_ip_address_port",
                table: "devices",
                columns: new[] { "ip_address", "port" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_departments_default_punch_policy_id",
                table: "departments",
                column: "default_punch_policy_id");

            migrationBuilder.CreateIndex(
                name: "idx_att_logs_device_event",
                table: "attendance_logs",
                columns: new[] { "device_id", "event_key" },
                unique: true,
                filter: "event_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_access_levels_name",
                table: "access_levels",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "idx_unmatched_device_event",
                table: "unmatched_device_events",
                columns: new[] { "device_id", "event_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "idx_unmatched_pending",
                table: "unmatched_device_events",
                column: "resolved_at");

            migrationBuilder.CreateIndex(
                name: "IX_unmatched_device_events_resolved_employee_id",
                table: "unmatched_device_events",
                column: "resolved_employee_id");

            migrationBuilder.AddForeignKey(
                name: "FK_departments_punch_policies_default_punch_policy_id",
                table: "departments",
                column: "default_punch_policy_id",
                principalTable: "punch_policies",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_employees_punch_policies_punch_policy_id",
                table: "employees",
                column: "punch_policy_id",
                principalTable: "punch_policies",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_shifts_holiday_calendars_holiday_calendar_id",
                table: "shifts",
                column: "holiday_calendar_id",
                principalTable: "holiday_calendars",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_departments_punch_policies_default_punch_policy_id",
                table: "departments");

            migrationBuilder.DropForeignKey(
                name: "FK_employees_punch_policies_punch_policy_id",
                table: "employees");

            migrationBuilder.DropForeignKey(
                name: "FK_shifts_holiday_calendars_holiday_calendar_id",
                table: "shifts");

            migrationBuilder.DropTable(
                name: "app_settings");

            migrationBuilder.DropTable(
                name: "unmatched_device_events");

            migrationBuilder.DropIndex(
                name: "IX_shifts_holiday_calendar_id",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "IX_shifts_name",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "IX_employees_punch_policy_id",
                table: "employees");

            migrationBuilder.DropIndex(
                name: "IX_devices_ip_address_port",
                table: "devices");

            migrationBuilder.DropIndex(
                name: "IX_departments_default_punch_policy_id",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "idx_att_logs_device_event",
                table: "attendance_logs");

            migrationBuilder.DropIndex(
                name: "IX_access_levels_name",
                table: "access_levels");

            migrationBuilder.DropColumn(
                name: "break_minutes",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "half_day_threshold_minutes",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "holiday_calendar_id",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "working_days",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "punch_policy_id",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "sync_cursor",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "default_punch_policy_id",
                table: "departments");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "departments");

            migrationBuilder.DropColumn(
                name: "event_key",
                table: "attendance_logs");

            migrationBuilder.RenameIndex(
                name: "idx_att_pairs_summary",
                table: "attendance_punch_pairs",
                newName: "IX_attendance_punch_pairs_summary_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_logs_device_id",
                table: "attendance_logs",
                column: "device_id");
        }
    }
}
