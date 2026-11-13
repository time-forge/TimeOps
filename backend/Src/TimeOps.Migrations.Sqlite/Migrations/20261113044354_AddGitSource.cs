using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddGitSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "source_path",
                table: "applications",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_repository_id",
                table: "applications",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_revision",
                table: "applications",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "value_files_json",
                table: "applications",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "commit_ref",
                table: "application_runs",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "commit_sha",
                table: "application_runs",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "commit_subject",
                table: "application_runs",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_path",
                table: "application_runs",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_repository_id",
                table: "application_runs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_revision",
                table: "application_runs",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "value_files_json",
                table: "application_runs",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateIndex(
                name: "ix_applications_workspace_id_source_repository_id",
                table: "applications",
                columns: new[] { "workspace_id", "source_repository_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_applications_source_repository_workspace_id_source_repository_id",
                table: "applications",
                columns: new[] { "workspace_id", "source_repository_id" },
                principalTable: "source_repositories",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_applications_source_repository_workspace_id_source_repository_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "ix_applications_workspace_id_source_repository_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "source_path",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "source_repository_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "source_revision",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "value_files_json",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "commit_ref",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "commit_sha",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "commit_subject",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "source_path",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "source_repository_id",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "source_revision",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "value_files_json",
                table: "application_runs");
        }
    }
}
