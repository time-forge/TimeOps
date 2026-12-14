using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class DockerRunQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_docker_application_runs_active_host",
                table: "docker_application_runs");

            migrationBuilder.CreateIndex(
                name: "ux_docker_application_runs_active_host",
                table: "docker_application_runs",
                column: "docker_host_id",
                unique: true,
                filter: "status = 'running'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_docker_application_runs_active_host",
                table: "docker_application_runs");

            migrationBuilder.CreateIndex(
                name: "ux_docker_application_runs_active_host",
                table: "docker_application_runs",
                column: "docker_host_id",
                unique: true,
                filter: "status IN ('queued', 'running')");
        }
    }
}
