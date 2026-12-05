using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerAppConfigVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "applied_config_version",
                table: "docker_applications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "config_version",
                table: "docker_applications",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "config_version",
                table: "docker_application_runs",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Existing applications and runs are version 1; a deployed application runs it (no "needs apply" after the upgrade).
            migrationBuilder.Sql("UPDATE docker_applications SET applied_config_version = 1 WHERE deployed = true;");

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_runs_workspace_id_docker_host_id_queued_",
                table: "docker_application_runs",
                columns: new[] { "workspace_id", "docker_host_id", "queued_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_docker_application_runs_workspace_id_docker_host_id_queued_",
                table: "docker_application_runs");

            migrationBuilder.DropColumn(
                name: "applied_config_version",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "config_version",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "config_version",
                table: "docker_application_runs");
        }
    }
}
