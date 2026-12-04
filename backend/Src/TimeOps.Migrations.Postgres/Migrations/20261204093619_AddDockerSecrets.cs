using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerSecrets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "secret_refs_json",
                table: "docker_applications",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "secret_group_ids_json",
                table: "docker_application_runs",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "secret_versions_json",
                table: "docker_application_runs",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "docker_app_secret_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_docker_app_secret_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_docker_app_secret_groups_docker_applications_workspace_id_d",
                        columns: x => new { x.workspace_id, x.docker_app_id },
                        principalTable: "docker_applications",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_docker_app_secret_groups_secret_group_workspace_id_group_id",
                        columns: x => new { x.workspace_id, x.group_id },
                        principalTable: "secret_groups",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            // Existing Docker applications attach the workspace's default group (its id is the workspace id), as new ones
            // do; the link reuses the application id (one link per application).
            migrationBuilder.Sql(
                "INSERT INTO docker_app_secret_groups (id, workspace_id, docker_app_id, group_id, position) " +
                "SELECT id, workspace_id, id, workspace_id, 0 FROM docker_applications;");

            migrationBuilder.CreateIndex(
                name: "ix_docker_app_secret_groups_workspace_id_docker_app_id_group_id",
                table: "docker_app_secret_groups",
                columns: new[] { "workspace_id", "docker_app_id", "group_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_docker_app_secret_groups_workspace_id_group_id",
                table: "docker_app_secret_groups",
                columns: new[] { "workspace_id", "group_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "docker_app_secret_groups");

            migrationBuilder.DropColumn(
                name: "secret_refs_json",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "secret_group_ids_json",
                table: "docker_application_runs");

            migrationBuilder.DropColumn(
                name: "secret_versions_json",
                table: "docker_application_runs");
        }
    }
}
