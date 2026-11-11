using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "application_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_name = table.Column<string>(type: "character varying(53)", maxLength: 53, nullable: false),
                    @namespace = table.Column<string>(name: "namespace", type: "character varying(63)", maxLength: 63, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    repo_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    chart = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    values_yaml = table.Column<string>(type: "character varying(64000)", maxLength: 64000, nullable: true),
                    yaml = table.Column<string>(type: "character varying(64000)", maxLength: 64000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    triggered_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    owner_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    queued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: true),
                    count_created = table.Column<int>(type: "integer", nullable: false),
                    count_updated = table.Column<int>(type: "integer", nullable: false),
                    count_unchanged = table.Column<int>(type: "integer", nullable: false),
                    count_conflict = table.Column<int>(type: "integer", nullable: false),
                    count_pruned = table.Column<int>(type: "integer", nullable: false),
                    count_failed = table.Column<int>(type: "integer", nullable: false),
                    error_message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    steps_json = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
                    objects_json = table.Column<string>(type: "character varying(256000)", maxLength: 256000, nullable: true),
                    log_bytes = table.Column<long>(type: "bigint", nullable: false),
                    log_truncated = table.Column<bool>(type: "boolean", nullable: false),
                    last_seq = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_runs", x => x.id);
                    table.UniqueConstraint("ak_application_runs_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_application_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "clusters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kube_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    node_count = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    last_checked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clusters", x => x.id);
                    table.UniqueConstraint("ak_cluster_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_clusters_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "application_run_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_id = table.Column<Guid>(type: "uuid", nullable: true),
                    seq_from = table.Column<long>(type: "bigint", nullable: false),
                    seq_to = table.Column<long>(type: "bigint", nullable: false),
                    content = table.Column<string>(type: "character varying(131072)", maxLength: 131072, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_run_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_application_run_logs_application_runs_workspace_id_run_id",
                        columns: x => new { x.workspace_id, x.run_id },
                        principalTable: "application_runs",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(53)", maxLength: 53, nullable: false),
                    @namespace = table.Column<string>(name: "namespace", type: "character varying(63)", maxLength: 63, nullable: false),
                    source_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    repo_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    chart = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    yaml = table.Column<string>(type: "character varying(64000)", maxLength: 64000, nullable: true),
                    values_yaml = table.Column<string>(type: "character varying(64000)", maxLength: 64000, nullable: true),
                    adopt_existing = table.Column<bool>(type: "boolean", nullable: false),
                    overwrite_secrets = table.Column<bool>(type: "boolean", nullable: false),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    inventory_json = table.Column<string>(type: "character varying(256000)", maxLength: 256000, nullable: false),
                    inventory_count = table.Column<int>(type: "integer", nullable: false),
                    last_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_applications", x => x.id);
                    table.UniqueConstraint("ak_applications_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_applications_cluster_workspace_id_cluster_id",
                        columns: x => new { x.workspace_id, x.cluster_id },
                        principalTable: "clusters",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_applications_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "cluster_nodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cluster_nodes", x => x.id);
                    table.ForeignKey(
                        name: "fk_cluster_nodes_clusters_workspace_id_cluster_id",
                        columns: x => new { x.workspace_id, x.cluster_id },
                        principalTable: "clusters",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cluster_nodes_servers_workspace_id_server_id",
                        columns: x => new { x.workspace_id, x.server_id },
                        principalTable: "servers",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_application_run_logs_workspace_id_run_id_seq_from",
                table: "application_run_logs",
                columns: new[] { "workspace_id", "run_id", "seq_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_application_runs_status_lease_expires_at",
                table: "application_runs",
                columns: new[] { "status", "lease_expires_at" });

            migrationBuilder.CreateIndex(
                name: "ix_application_runs_workspace_id_app_id_queued_at",
                table: "application_runs",
                columns: new[] { "workspace_id", "app_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_application_runs_workspace_id_queued_at",
                table: "application_runs",
                columns: new[] { "workspace_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ux_application_runs_active_cluster",
                table: "application_runs",
                column: "cluster_id",
                unique: true,
                filter: "status IN ('queued', 'running')");

            migrationBuilder.CreateIndex(
                name: "ix_applications_workspace_id_cluster_id_namespace_name",
                table: "applications",
                columns: new[] { "workspace_id", "cluster_id", "namespace", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_applications_workspace_id_name",
                table: "applications",
                columns: new[] { "workspace_id", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_cluster_nodes_workspace_id_cluster_id",
                table: "cluster_nodes",
                columns: new[] { "workspace_id", "cluster_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cluster_nodes_workspace_id_server_id",
                table: "cluster_nodes",
                columns: new[] { "workspace_id", "server_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clusters_workspace_id_name",
                table: "clusters",
                columns: new[] { "workspace_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "application_run_logs");

            migrationBuilder.DropTable(
                name: "applications");

            migrationBuilder.DropTable(
                name: "cluster_nodes");

            migrationBuilder.DropTable(
                name: "application_runs");

            migrationBuilder.DropTable(
                name: "clusters");
        }
    }
}
