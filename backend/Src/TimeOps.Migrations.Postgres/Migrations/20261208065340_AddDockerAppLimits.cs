using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerAppLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "cpu_limit_millicores",
                table: "docker_applications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cpu_shares",
                table: "docker_applications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cpuset",
                table: "docker_applications",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "memory_limit_mib",
                table: "docker_applications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "memory_reservation_mib",
                table: "docker_applications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "memory_swap_mib",
                table: "docker_applications",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cpu_limit_millicores",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "cpu_shares",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "cpuset",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "memory_limit_mib",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "memory_reservation_mib",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "memory_swap_mib",
                table: "docker_applications");
        }
    }
}
