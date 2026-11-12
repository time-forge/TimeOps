using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class CascadeWorkspaceChildren : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_applications_cluster_workspace_id_cluster_id",
                table: "applications");

            migrationBuilder.DropForeignKey(
                name: "fk_cluster_nodes_servers_workspace_id_server_id",
                table: "cluster_nodes");

            migrationBuilder.DropForeignKey(
                name: "fk_servers_credentials_workspace_id_credential_id",
                table: "servers");

            migrationBuilder.AddForeignKey(
                name: "fk_applications_cluster_workspace_id_cluster_id",
                table: "applications",
                columns: new[] { "workspace_id", "cluster_id" },
                principalTable: "clusters",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_cluster_nodes_servers_workspace_id_server_id",
                table: "cluster_nodes",
                columns: new[] { "workspace_id", "server_id" },
                principalTable: "servers",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_servers_credentials_workspace_id_credential_id",
                table: "servers",
                columns: new[] { "workspace_id", "credential_id" },
                principalTable: "credentials",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_applications_cluster_workspace_id_cluster_id",
                table: "applications");

            migrationBuilder.DropForeignKey(
                name: "fk_cluster_nodes_servers_workspace_id_server_id",
                table: "cluster_nodes");

            migrationBuilder.DropForeignKey(
                name: "fk_servers_credentials_workspace_id_credential_id",
                table: "servers");

            migrationBuilder.AddForeignKey(
                name: "fk_applications_cluster_workspace_id_cluster_id",
                table: "applications",
                columns: new[] { "workspace_id", "cluster_id" },
                principalTable: "clusters",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_cluster_nodes_servers_workspace_id_server_id",
                table: "cluster_nodes",
                columns: new[] { "workspace_id", "server_id" },
                principalTable: "servers",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_servers_credentials_workspace_id_credential_id",
                table: "servers",
                columns: new[] { "workspace_id", "credential_id" },
                principalTable: "credentials",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
