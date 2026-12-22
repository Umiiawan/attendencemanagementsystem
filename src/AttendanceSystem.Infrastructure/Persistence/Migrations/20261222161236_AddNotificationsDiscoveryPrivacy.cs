using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationsDiscoveryPrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "app_discovery_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    auto_discovery_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    scan_on_startup = table.Column<bool>(type: "boolean", nullable: false),
                    scan_on_network_changes = table.Column<bool>(type: "boolean", nullable: false),
                    periodic_discovery_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    periodic_interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    authorized_interface_ids = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_completed_scan_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_scan_state = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    last_scan_result_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_app_discovery_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "app_image_privacy_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    snapshot_collection_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    snapshot_retention_days = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_app_image_privacy_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "attendance_snapshots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendance_log_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    storage_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_snapshots", x => x.id);
                    table.ForeignKey(
                        name: "FK_attendance_snapshots_attendance_logs_attendance_log_id",
                        column: x => x.attendance_log_id,
                        principalTable: "attendance_logs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attendance_snapshots_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_attendance_snapshots_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "device_notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dedup_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_device_notifications_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "device_notification_reads",
                columns: table => new
                {
                    notification_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_notification_reads", x => new { x.notification_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_device_notification_reads_device_notifications_notification~",
                        column: x => x.notification_id,
                        principalTable: "device_notifications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_device_notification_reads_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "idx_attendance_snapshots_captured",
                table: "attendance_snapshots",
                column: "captured_at");

            migrationBuilder.CreateIndex(
                name: "idx_attendance_snapshots_event",
                table: "attendance_snapshots",
                column: "attendance_log_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_attendance_snapshots_device_id",
                table: "attendance_snapshots",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_snapshots_employee_id",
                table: "attendance_snapshots",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "idx_device_notification_reads_user",
                table: "device_notification_reads",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "idx_device_notifications_created",
                table: "device_notifications",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "idx_device_notifications_dedup",
                table: "device_notifications",
                column: "dedup_key");

            migrationBuilder.CreateIndex(
                name: "idx_device_notifications_device_category",
                table: "device_notifications",
                columns: new[] { "device_id", "category", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "app_discovery_settings");

            migrationBuilder.DropTable(
                name: "app_image_privacy_settings");

            migrationBuilder.DropTable(
                name: "attendance_snapshots");

            migrationBuilder.DropTable(
                name: "device_notification_reads");

            migrationBuilder.DropTable(
                name: "device_notifications");
        }
    }
}
