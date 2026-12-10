using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerAppEnvironments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "docker_host_id",
                table: "environment_rules",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "target",
                table: "environment_rules",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "cluster");

            migrationBuilder.AddColumn<Guid>(
                name: "environment_id",
                table: "docker_applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_environment_rules_workspace_id_docker_host_id",
                table: "environment_rules",
                columns: new[] { "workspace_id", "docker_host_id" });

            migrationBuilder.CreateIndex(
                name: "ix_docker_applications_environment_id",
                table: "docker_applications",
                column: "environment_id");

            migrationBuilder.CreateIndex(
                name: "ix_docker_applications_workspace_id_environment_id",
                table: "docker_applications",
                columns: new[] { "workspace_id", "environment_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_docker_applications_app_environment_environment_id",
                table: "docker_applications",
                column: "environment_id",
                principalTable: "environments",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_environment_rules_docker_hosts_workspace_id_docker_host_id",
                table: "environment_rules",
                columns: new[] { "workspace_id", "docker_host_id" },
                principalTable: "docker_hosts",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_docker_applications_app_environment_environment_id",
                table: "docker_applications");

            migrationBuilder.DropForeignKey(
                name: "fk_environment_rules_docker_hosts_workspace_id_docker_host_id",
                table: "environment_rules");

            migrationBuilder.DropIndex(
                name: "ix_environment_rules_workspace_id_docker_host_id",
                table: "environment_rules");

            migrationBuilder.DropIndex(
                name: "ix_docker_applications_environment_id",
                table: "docker_applications");

            migrationBuilder.DropIndex(
                name: "ix_docker_applications_workspace_id_environment_id",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "docker_host_id",
                table: "environment_rules");

            migrationBuilder.DropColumn(
                name: "target",
                table: "environment_rules");

            migrationBuilder.DropColumn(
                name: "environment_id",
                table: "docker_applications");
        }
    }
}
