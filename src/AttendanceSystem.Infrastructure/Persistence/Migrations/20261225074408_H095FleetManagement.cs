using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class H095FleetManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "connection_latency_ms",
                table: "devices",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "firmware_version",
                table: "devices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_attendance_sync_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "scheduled_sync_enabled",
                table: "devices",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "acknowledged_at",
                table: "device_notifications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "acknowledged_by",
                table: "device_notifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "device_sync_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancel_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    stage = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    attendance_stored = table.Column<int>(type: "integer", nullable: true),
                    access_stored = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_sync_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_device_sync_runs_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_device_sync_runs_device_id_started_at",
                table: "device_sync_runs",
                columns: new[] { "device_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "IX_device_sync_runs_started_at",
                table: "device_sync_runs",
                column: "started_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_sync_runs");

            migrationBuilder.DropColumn(
                name: "connection_latency_ms",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "firmware_version",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "last_attendance_sync_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "scheduled_sync_enabled",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "acknowledged_at",
                table: "device_notifications");

            migrationBuilder.DropColumn(
                name: "acknowledged_by",
                table: "device_notifications");
        }
    }
}
