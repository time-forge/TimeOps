using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspaceSecrets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "managed_secret_keys_json",
                table: "applications",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "managed_secret_name",
                table: "applications",
                type: "TEXT",
                maxLength: 253,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secret_refs_json",
                table: "applications",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "managed_secret_keys_json",
                table: "application_runs",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "managed_secret_name",
                table: "application_runs",
                type: "TEXT",
                maxLength: 253,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secret_versions_json",
                table: "application_runs",
                type: "TEXT",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warnings_json",
                table: "application_runs",
                type: "TEXT",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "workspace_secrets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    value_ciphertext = table.Column<string>(type: "TEXT", maxLength: 45000, nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    created_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_secrets", x => x.id);
                    table.UniqueConstraint("ak_workspace_secret_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_workspace_secrets_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "secret_apply_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    secret_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    app_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cluster_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    from_run_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    order = table.Column<int>(type: "INTEGER", nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    run_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    created_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_secret_apply_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_secret_apply_items_workspace_secret_workspace_id_secret_id",
                        columns: x => new { x.workspace_id, x.secret_id },
                        principalTable: "workspace_secrets",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_secret_apply_items_status_cluster_id_order",
                table: "secret_apply_items",
                columns: new[] { "status", "cluster_id", "order" });

            migrationBuilder.CreateIndex(
                name: "ix_secret_apply_items_workspace_id_secret_id",
                table: "secret_apply_items",
                columns: new[] { "workspace_id", "secret_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_secrets_workspace_id_name",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "secret_apply_items");

            migrationBuilder.DropTable(
                name: "workspace_secrets");

            migrationBuilder.DropColumn(
                name: "managed_secret_keys_json",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "managed_secret_name",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "secret_refs_json",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "managed_secret_keys_json",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "managed_secret_name",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "secret_versions_json",
                table: "application_runs");

            migrationBuilder.DropColumn(
                name: "warnings_json",
                table: "application_runs");
        }
    }
}
