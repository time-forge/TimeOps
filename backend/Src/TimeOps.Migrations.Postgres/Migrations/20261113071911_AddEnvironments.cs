using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddEnvironments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "environment_id",
                table: "secret_group_scopes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "environment_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "environments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    color = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    @protected = table.Column<bool>(name: "protected", type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_environments", x => x.id);
                    table.UniqueConstraint("ak_environments_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_environments_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "environment_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    environment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: true),
                    namespace_pattern = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_environment_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_environment_rules_clusters_workspace_id_cluster_id",
                        columns: x => new { x.workspace_id, x.cluster_id },
                        principalTable: "clusters",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_environment_rules_environments_workspace_id_environment_id",
                        columns: x => new { x.workspace_id, x.environment_id },
                        principalTable: "environments",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_secret_group_scopes_workspace_id_environment_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "environment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_applications_environment_id",
                table: "applications",
                column: "environment_id");

            migrationBuilder.CreateIndex(
                name: "ix_applications_workspace_id_environment_id",
                table: "applications",
                columns: new[] { "workspace_id", "environment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_environment_rules_workspace_id_cluster_id",
                table: "environment_rules",
                columns: new[] { "workspace_id", "cluster_id" });

            migrationBuilder.CreateIndex(
                name: "ix_environment_rules_workspace_id_environment_id",
                table: "environment_rules",
                columns: new[] { "workspace_id", "environment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_environments_workspace_id_normalized_name",
                table: "environments",
                columns: new[] { "workspace_id", "normalized_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_environments_workspace_id_sort_order",
                table: "environments",
                columns: new[] { "workspace_id", "sort_order" });

            migrationBuilder.AddForeignKey(
                name: "fk_applications_app_environment_environment_id",
                table: "applications",
                column: "environment_id",
                principalTable: "environments",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_group_scopes_environments_workspace_id_environment_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "environment_id" },
                principalTable: "environments",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_applications_app_environment_environment_id",
                table: "applications");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_group_scopes_environments_workspace_id_environment_id",
                table: "secret_group_scopes");

            migrationBuilder.DropTable(
                name: "environment_rules");

            migrationBuilder.DropTable(
                name: "environments");

            migrationBuilder.DropIndex(
                name: "ix_secret_group_scopes_workspace_id_environment_id",
                table: "secret_group_scopes");

            migrationBuilder.DropIndex(
                name: "ix_applications_environment_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "ix_applications_workspace_id_environment_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "environment_id",
                table: "secret_group_scopes");

            migrationBuilder.DropColumn(
                name: "environment_id",
                table: "applications");
        }
    }
}
