using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddSecretGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workspace_secrets_workspace_id_name",
                table: "workspace_secrets");

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "workspace_secrets",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AlterColumn<string>(
                name: "secret_versions_json",
                table: "application_runs",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(6000)",
                oldMaxLength: 6000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secret_group_ids_json",
                table: "application_runs",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "secret_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_secret_groups", x => x.id);
                    table.UniqueConstraint("ak_secret_group_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_secret_groups_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_secret_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_secret_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_secret_groups_applications_workspace_id_app_id",
                        columns: x => new { x.workspace_id, x.app_id },
                        principalTable: "applications",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_app_secret_groups_secret_group_workspace_id_group_id",
                        columns: x => new { x.workspace_id, x.group_id },
                        principalTable: "secret_groups",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "secret_group_scopes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: true),
                    namespace_pattern = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_secret_group_scopes", x => x.id);
                    table.ForeignKey(
                        name: "fk_secret_group_scopes_clusters_workspace_id_cluster_id",
                        columns: x => new { x.workspace_id, x.cluster_id },
                        principalTable: "clusters",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_secret_group_scopes_secret_groups_workspace_id_group_id",
                        columns: x => new { x.workspace_id, x.group_id },
                        principalTable: "secret_groups",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            // Backfill (hand-written, same SQL on SQLite and Postgres): every workspace gets its default group, whose id
            // is the workspace id; existing secrets move into it and existing applications attach it. Ids are copied from
            // existing rows, so no provider-specific GUID function is needed.
            migrationBuilder.Sql(
                "INSERT INTO secret_groups (id, workspace_id, name, description, provider, created_by, created_at) " +
                "SELECT id, id, 'default', NULL, 'timeops', 'System', created_at FROM workspaces;");
            migrationBuilder.Sql("UPDATE workspace_secrets SET group_id = workspace_id;");
            migrationBuilder.Sql(
                "INSERT INTO app_secret_groups (id, workspace_id, app_id, group_id, position) " +
                "SELECT id, workspace_id, id, workspace_id, 0 FROM applications;");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_secrets_workspace_id_group_id_name",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "group_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_secrets_workspace_id_name",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_app_secret_groups_workspace_id_app_id_group_id",
                table: "app_secret_groups",
                columns: new[] { "workspace_id", "app_id", "group_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_secret_groups_workspace_id_group_id",
                table: "app_secret_groups",
                columns: new[] { "workspace_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_secret_group_scopes_workspace_id_cluster_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "cluster_id" });

            migrationBuilder.CreateIndex(
                name: "ix_secret_group_scopes_workspace_id_group_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_secret_groups_workspace_id_name",
                table: "secret_groups",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_secrets_secret_groups_workspace_id_group_id",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_workspace_secrets_secret_groups_workspace_id_group_id",
                table: "workspace_secrets");

            migrationBuilder.DropTable(
                name: "app_secret_groups");

            migrationBuilder.DropTable(
                name: "secret_group_scopes");

            migrationBuilder.DropTable(
                name: "secret_groups");

            migrationBuilder.DropIndex(
                name: "ix_workspace_secrets_workspace_id_group_id_name",
                table: "workspace_secrets");

            migrationBuilder.DropIndex(
                name: "ix_workspace_secrets_workspace_id_name",
                table: "workspace_secrets");

            migrationBuilder.DropColumn(
                name: "group_id",
                table: "workspace_secrets");

            migrationBuilder.DropColumn(
                name: "secret_group_ids_json",
                table: "application_runs");

            migrationBuilder.AlterColumn<string>(
                name: "secret_versions_json",
                table: "application_runs",
                type: "character varying(6000)",
                maxLength: 6000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20000)",
                oldMaxLength: 20000,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_secrets_workspace_id_name",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "name" },
                unique: true);
        }
    }
}
