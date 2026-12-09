using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase2HardwareAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_door_events_device_id",
                table: "door_events");

            migrationBuilder.AddColumn<string>(
                name: "direction",
                table: "door_events",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "event_key",
                table: "door_events",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "raw_payload",
                table: "door_events",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "resolution_notes",
                table: "door_events",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "vendor_event_id",
                table: "door_events",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ip_address",
                table: "devices",
                type: "character varying(253)",
                maxLength: 253,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(45)",
                oldMaxLength: 45);

            migrationBuilder.AddColumn<string>(
                name: "capabilities",
                table: "devices",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "consecutive_failures",
                table: "devices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "credentials_encrypted",
                table: "devices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "credentials_updated_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_enabled",
                table: "devices",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_attempt_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_connected_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_error",
                table: "devices",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_error_code",
                table: "devices",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "sync_interval_seconds",
                table: "devices",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>(
                name: "time_zone",
                table: "devices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "timeout_seconds",
                table: "devices",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.CreateTable(
                name: "employee_device_sync",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "pending"),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_success_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    last_error_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    device_user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    credentials_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_device_sync", x => x.id);
                    table.ForeignKey(
                        name: "FK_employee_device_sync_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_device_sync_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "idx_door_events_device_event",
                table: "door_events",
                columns: new[] { "device_id", "event_key" },
                unique: true,
                filter: "event_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_employee_device_sync_device_id",
                table: "employee_device_sync",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_device_sync_employee_id_device_id",
                table: "employee_device_sync",
                columns: new[] { "employee_id", "device_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employee_device_sync");

            migrationBuilder.DropIndex(
                name: "idx_door_events_device_event",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "direction",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "event_key",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "raw_payload",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "resolution_notes",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "vendor_event_id",
                table: "door_events");

            migrationBuilder.DropColumn(
                name: "capabilities",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "consecutive_failures",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "credentials_encrypted",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "credentials_updated_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "is_enabled",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "last_attempt_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "last_connected_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "last_error",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "last_error_code",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "sync_interval_seconds",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "time_zone",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "timeout_seconds",
                table: "devices");

            migrationBuilder.AlterColumn<string>(
                name: "ip_address",
                table: "devices",
                type: "character varying(45)",
                maxLength: 45,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(253)",
                oldMaxLength: 253);

            migrationBuilder.CreateIndex(
                name: "IX_door_events_device_id",
                table: "door_events",
                column: "device_id");
        }
    }
}
