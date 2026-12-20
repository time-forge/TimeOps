using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class RenameSecretGroupsToVariableGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_app_secret_groups_applications_workspace_id_app_id",
                table: "app_secret_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_app_secret_groups_secret_group_workspace_id_group_id",
                table: "app_secret_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_docker_app_secret_groups_docker_applications_workspace_id_docker_app_id",
                table: "docker_app_secret_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_docker_app_secret_groups_secret_group_workspace_id_group_id",
                table: "docker_app_secret_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_apply_items_workspace_secret_workspace_id_secret_id",
                table: "secret_apply_items");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_apply_items_workspace_variable_workspace_id_variable_id",
                table: "secret_apply_items");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_group_scopes_clusters_workspace_id_cluster_id",
                table: "secret_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_group_scopes_environments_workspace_id_environment_id",
                table: "secret_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_group_scopes_secret_groups_workspace_id_group_id",
                table: "secret_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_secret_groups_workspaces_workspace_id",
                table: "secret_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_workspace_secrets_secret_groups_workspace_id_group_id",
                table: "workspace_secrets");

            migrationBuilder.DropForeignKey(
                name: "fk_workspace_variables_secret_groups_workspace_id_group_id",
                table: "workspace_variables");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_secret_group_workspace_id_id",
                table: "secret_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_secret_groups",
                table: "secret_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_secret_group_scopes",
                table: "secret_group_scopes");

            migrationBuilder.DropPrimaryKey(
                name: "pk_secret_apply_items",
                table: "secret_apply_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_secret_apply_items_one_source",
                table: "secret_apply_items");

            migrationBuilder.DropPrimaryKey(
                name: "pk_docker_app_secret_groups",
                table: "docker_app_secret_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_app_secret_groups",
                table: "app_secret_groups");

            migrationBuilder.RenameTable(
                name: "secret_groups",
                newName: "variable_groups");

            migrationBuilder.RenameTable(
                name: "secret_group_scopes",
                newName: "variable_group_scopes");

            migrationBuilder.RenameTable(
                name: "secret_apply_items",
                newName: "apply_items");

            migrationBuilder.RenameTable(
                name: "docker_app_secret_groups",
                newName: "docker_app_variable_groups");

            migrationBuilder.RenameTable(
                name: "app_secret_groups",
                newName: "app_variable_groups");

            migrationBuilder.RenameColumn(
                name: "secret_group_ids_json",
                table: "docker_application_runs",
                newName: "variable_group_ids_json");

            migrationBuilder.RenameColumn(
                name: "secret_group_ids_json",
                table: "application_runs",
                newName: "variable_group_ids_json");

            migrationBuilder.RenameIndex(
                name: "ix_secret_groups_workspace_id_name",
                table: "variable_groups",
                newName: "ix_variable_groups_workspace_id_name");

            migrationBuilder.RenameIndex(
                name: "ix_secret_group_scopes_workspace_id_group_id",
                table: "variable_group_scopes",
                newName: "ix_variable_group_scopes_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_secret_group_scopes_workspace_id_environment_id",
                table: "variable_group_scopes",
                newName: "ix_variable_group_scopes_workspace_id_environment_id");

            migrationBuilder.RenameIndex(
                name: "ix_secret_group_scopes_workspace_id_cluster_id",
                table: "variable_group_scopes",
                newName: "ix_variable_group_scopes_workspace_id_cluster_id");

            migrationBuilder.RenameIndex(
                name: "ix_secret_apply_items_workspace_id_variable_id",
                table: "apply_items",
                newName: "ix_apply_items_workspace_id_variable_id");

            migrationBuilder.RenameIndex(
                name: "ix_secret_apply_items_workspace_id_secret_id",
                table: "apply_items",
                newName: "ix_apply_items_workspace_id_secret_id");

            migrationBuilder.RenameIndex(
                name: "ix_secret_apply_items_status_cluster_id_order",
                table: "apply_items",
                newName: "ix_apply_items_status_cluster_id_order");

            migrationBuilder.RenameIndex(
                name: "ix_docker_app_secret_groups_workspace_id_group_id",
                table: "docker_app_variable_groups",
                newName: "ix_docker_app_variable_groups_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_docker_app_secret_groups_workspace_id_docker_app_id_group_id",
                table: "docker_app_variable_groups",
                newName: "ix_docker_app_variable_groups_workspace_id_docker_app_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_app_secret_groups_workspace_id_group_id",
                table: "app_variable_groups",
                newName: "ix_app_variable_groups_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_app_secret_groups_workspace_id_app_id_group_id",
                table: "app_variable_groups",
                newName: "ix_app_variable_groups_workspace_id_app_id_group_id");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_variable_group_workspace_id_id",
                table: "variable_groups",
                columns: new[] { "workspace_id", "id" });

            migrationBuilder.AddPrimaryKey(
                name: "pk_variable_groups",
                table: "variable_groups",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_variable_group_scopes",
                table: "variable_group_scopes",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_apply_items",
                table: "apply_items",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_docker_app_variable_groups",
                table: "docker_app_variable_groups",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_app_variable_groups",
                table: "app_variable_groups",
                column: "id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_apply_items_one_source",
                table: "apply_items",
                sql: "(secret_id IS NULL) <> (variable_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_app_variable_groups_applications_workspace_id_app_id",
                table: "app_variable_groups",
                columns: new[] { "workspace_id", "app_id" },
                principalTable: "applications",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_app_variable_groups_variable_group_workspace_id_group_id",
                table: "app_variable_groups",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "variable_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_apply_items_workspace_secret_workspace_id_secret_id",
                table: "apply_items",
                columns: new[] { "workspace_id", "secret_id" },
                principalTable: "workspace_secrets",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_apply_items_workspace_variable_workspace_id_variable_id",
                table: "apply_items",
                columns: new[] { "workspace_id", "variable_id" },
                principalTable: "workspace_variables",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_docker_app_variable_groups_docker_applications_workspace_id_docker_app_id",
                table: "docker_app_variable_groups",
                columns: new[] { "workspace_id", "docker_app_id" },
                principalTable: "docker_applications",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_docker_app_variable_groups_variable_group_workspace_id_group_id",
                table: "docker_app_variable_groups",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "variable_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_variable_group_scopes_clusters_workspace_id_cluster_id",
                table: "variable_group_scopes",
                columns: new[] { "workspace_id", "cluster_id" },
                principalTable: "clusters",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_variable_group_scopes_environments_workspace_id_environment_id",
                table: "variable_group_scopes",
                columns: new[] { "workspace_id", "environment_id" },
                principalTable: "environments",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_variable_group_scopes_variable_groups_workspace_id_group_id",
                table: "variable_group_scopes",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "variable_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_variable_groups_workspaces_workspace_id",
                table: "variable_groups",
                column: "workspace_id",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_secrets_variable_groups_workspace_id_group_id",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "variable_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_variables_variable_groups_workspace_id_group_id",
                table: "workspace_variables",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "variable_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_app_variable_groups_applications_workspace_id_app_id",
                table: "app_variable_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_app_variable_groups_variable_group_workspace_id_group_id",
                table: "app_variable_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_apply_items_workspace_secret_workspace_id_secret_id",
                table: "apply_items");

            migrationBuilder.DropForeignKey(
                name: "fk_apply_items_workspace_variable_workspace_id_variable_id",
                table: "apply_items");

            migrationBuilder.DropForeignKey(
                name: "fk_docker_app_variable_groups_docker_applications_workspace_id_docker_app_id",
                table: "docker_app_variable_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_docker_app_variable_groups_variable_group_workspace_id_group_id",
                table: "docker_app_variable_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_variable_group_scopes_clusters_workspace_id_cluster_id",
                table: "variable_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_variable_group_scopes_environments_workspace_id_environment_id",
                table: "variable_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_variable_group_scopes_variable_groups_workspace_id_group_id",
                table: "variable_group_scopes");

            migrationBuilder.DropForeignKey(
                name: "fk_variable_groups_workspaces_workspace_id",
                table: "variable_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_workspace_secrets_variable_groups_workspace_id_group_id",
                table: "workspace_secrets");

            migrationBuilder.DropForeignKey(
                name: "fk_workspace_variables_variable_groups_workspace_id_group_id",
                table: "workspace_variables");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_variable_group_workspace_id_id",
                table: "variable_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_variable_groups",
                table: "variable_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_variable_group_scopes",
                table: "variable_group_scopes");

            migrationBuilder.DropPrimaryKey(
                name: "pk_docker_app_variable_groups",
                table: "docker_app_variable_groups");

            migrationBuilder.DropPrimaryKey(
                name: "pk_apply_items",
                table: "apply_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_apply_items_one_source",
                table: "apply_items");

            migrationBuilder.DropPrimaryKey(
                name: "pk_app_variable_groups",
                table: "app_variable_groups");

            migrationBuilder.RenameTable(
                name: "variable_groups",
                newName: "secret_groups");

            migrationBuilder.RenameTable(
                name: "variable_group_scopes",
                newName: "secret_group_scopes");

            migrationBuilder.RenameTable(
                name: "docker_app_variable_groups",
                newName: "docker_app_secret_groups");

            migrationBuilder.RenameTable(
                name: "apply_items",
                newName: "secret_apply_items");

            migrationBuilder.RenameTable(
                name: "app_variable_groups",
                newName: "app_secret_groups");

            migrationBuilder.RenameColumn(
                name: "variable_group_ids_json",
                table: "docker_application_runs",
                newName: "secret_group_ids_json");

            migrationBuilder.RenameColumn(
                name: "variable_group_ids_json",
                table: "application_runs",
                newName: "secret_group_ids_json");

            migrationBuilder.RenameIndex(
                name: "ix_variable_groups_workspace_id_name",
                table: "secret_groups",
                newName: "ix_secret_groups_workspace_id_name");

            migrationBuilder.RenameIndex(
                name: "ix_variable_group_scopes_workspace_id_group_id",
                table: "secret_group_scopes",
                newName: "ix_secret_group_scopes_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_variable_group_scopes_workspace_id_environment_id",
                table: "secret_group_scopes",
                newName: "ix_secret_group_scopes_workspace_id_environment_id");

            migrationBuilder.RenameIndex(
                name: "ix_variable_group_scopes_workspace_id_cluster_id",
                table: "secret_group_scopes",
                newName: "ix_secret_group_scopes_workspace_id_cluster_id");

            migrationBuilder.RenameIndex(
                name: "ix_docker_app_variable_groups_workspace_id_group_id",
                table: "docker_app_secret_groups",
                newName: "ix_docker_app_secret_groups_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_docker_app_variable_groups_workspace_id_docker_app_id_group_id",
                table: "docker_app_secret_groups",
                newName: "ix_docker_app_secret_groups_workspace_id_docker_app_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_apply_items_workspace_id_variable_id",
                table: "secret_apply_items",
                newName: "ix_secret_apply_items_workspace_id_variable_id");

            migrationBuilder.RenameIndex(
                name: "ix_apply_items_workspace_id_secret_id",
                table: "secret_apply_items",
                newName: "ix_secret_apply_items_workspace_id_secret_id");

            migrationBuilder.RenameIndex(
                name: "ix_apply_items_status_cluster_id_order",
                table: "secret_apply_items",
                newName: "ix_secret_apply_items_status_cluster_id_order");

            migrationBuilder.RenameIndex(
                name: "ix_app_variable_groups_workspace_id_group_id",
                table: "app_secret_groups",
                newName: "ix_app_secret_groups_workspace_id_group_id");

            migrationBuilder.RenameIndex(
                name: "ix_app_variable_groups_workspace_id_app_id_group_id",
                table: "app_secret_groups",
                newName: "ix_app_secret_groups_workspace_id_app_id_group_id");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_secret_group_workspace_id_id",
                table: "secret_groups",
                columns: new[] { "workspace_id", "id" });

            migrationBuilder.AddPrimaryKey(
                name: "pk_secret_groups",
                table: "secret_groups",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_secret_group_scopes",
                table: "secret_group_scopes",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_docker_app_secret_groups",
                table: "docker_app_secret_groups",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_secret_apply_items",
                table: "secret_apply_items",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_app_secret_groups",
                table: "app_secret_groups",
                column: "id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_secret_apply_items_one_source",
                table: "secret_apply_items",
                sql: "(secret_id IS NULL) <> (variable_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_app_secret_groups_applications_workspace_id_app_id",
                table: "app_secret_groups",
                columns: new[] { "workspace_id", "app_id" },
                principalTable: "applications",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_app_secret_groups_secret_group_workspace_id_group_id",
                table: "app_secret_groups",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_docker_app_secret_groups_docker_applications_workspace_id_docker_app_id",
                table: "docker_app_secret_groups",
                columns: new[] { "workspace_id", "docker_app_id" },
                principalTable: "docker_applications",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_docker_app_secret_groups_secret_group_workspace_id_group_id",
                table: "docker_app_secret_groups",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_apply_items_workspace_secret_workspace_id_secret_id",
                table: "secret_apply_items",
                columns: new[] { "workspace_id", "secret_id" },
                principalTable: "workspace_secrets",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_apply_items_workspace_variable_workspace_id_variable_id",
                table: "secret_apply_items",
                columns: new[] { "workspace_id", "variable_id" },
                principalTable: "workspace_variables",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_group_scopes_clusters_workspace_id_cluster_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "cluster_id" },
                principalTable: "clusters",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_group_scopes_environments_workspace_id_environment_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "environment_id" },
                principalTable: "environments",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_group_scopes_secret_groups_workspace_id_group_id",
                table: "secret_group_scopes",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_secret_groups_workspaces_workspace_id",
                table: "secret_groups",
                column: "workspace_id",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_secrets_secret_groups_workspace_id_group_id",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_variables_secret_groups_workspace_id_group_id",
                table: "workspace_variables",
                columns: new[] { "workspace_id", "group_id" },
                principalTable: "secret_groups",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }
    }
}
