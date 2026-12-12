using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddBuilds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "build_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    build_method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: true),
                    repository_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    revision = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    source_path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    docker_host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_host_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    dockerfile_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    context_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    image_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    image_tag = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    no_cache = table.Column<bool>(type: "boolean", nullable: false),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    rebuild_of_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    triggered_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    owner_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    queued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    built_tag = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    image_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    context_bytes = table.Column<long>(type: "bigint", nullable: true),
                    error_message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    steps_json = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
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
                    table.PrimaryKey("pk_build_runs", x => x.id);
                    table.UniqueConstraint("ak_build_runs_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_build_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "build_run_logs",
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
                    table.PrimaryKey("pk_build_run_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_build_run_logs_build_runs_workspace_id_run_id",
                        columns: x => new { x.workspace_id, x.run_id },
                        principalTable: "build_runs",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_build_run_logs_workspace_id_run_id_seq_from",
                table: "build_run_logs",
                columns: new[] { "workspace_id", "run_id", "seq_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_build_runs_status_lease_expires_at",
                table: "build_runs",
                columns: new[] { "status", "lease_expires_at" });

            migrationBuilder.CreateIndex(
                name: "ix_build_runs_workspace_id_docker_host_id_queued_at",
                table: "build_runs",
                columns: new[] { "workspace_id", "docker_host_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_build_runs_workspace_id_queued_at",
                table: "build_runs",
                columns: new[] { "workspace_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_build_runs_workspace_id_repository_id_queued_at",
                table: "build_runs",
                columns: new[] { "workspace_id", "repository_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ux_build_runs_active_host",
                table: "build_runs",
                column: "docker_host_id",
                unique: true,
                filter: "status IN ('queued', 'running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "build_run_logs");

            migrationBuilder.DropTable(
                name: "build_runs");
        }
    }
}
