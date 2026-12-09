using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SprintECommercialLicense : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "product_name",
                table: "licenses",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "validity_start",
                table: "licenses",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            // Existing licenses predate the validity-start field: use their issue date and the product default.
            migrationBuilder.Sql("UPDATE licenses SET validity_start = issued_at;");
            migrationBuilder.Sql("UPDATE licenses SET product_name = 'Attendance System' WHERE product_name = '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "product_name",
                table: "licenses");

            migrationBuilder.DropColumn(
                name: "validity_start",
                table: "licenses");
        }
    }
}
