using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeePhotoMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "photo_content_type",
                table: "employees",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "photo_size_bytes",
                table: "employees",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "photo_storage_key",
                table: "employees",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "photo_content_type",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "photo_size_bytes",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "photo_storage_key",
                table: "employees");
        }
    }
}
