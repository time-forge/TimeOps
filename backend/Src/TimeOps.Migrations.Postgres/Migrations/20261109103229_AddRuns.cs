using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "provision_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    server_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    server_host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    profile = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    profile_hash = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    check_mode = table.Column<bool>(type: "boolean", nullable: false),
                    inputs_json = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    step_count = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    triggered_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    owner_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    queued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    count_ok = table.Column<int>(type: "integer", nullable: false),
                    count_changed = table.Column<int>(type: "integer", nullable: false),
                    count_failed = table.Column<int>(type: "integer", nullable: false),
                    count_skipped = table.Column<int>(type: "integer", nullable: false),
                    error_message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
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
                    table.PrimaryKey("pk_provision_runs", x => x.id);
                    table.UniqueConstraint("ak_provision_runs_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_provision_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "provision_run_logs",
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
                    table.PrimaryKey("pk_provision_run_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_provision_run_logs_provision_runs_workspace_id_run_id",
                        columns: x => new { x.workspace_id, x.run_id },
                        principalTable: "provision_runs",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "provision_run_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    step_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provision_run_steps", x => x.id);
                    table.ForeignKey(
                        name: "fk_provision_run_steps_provision_runs_workspace_id_run_id",
                        columns: x => new { x.workspace_id, x.run_id },
                        principalTable: "provision_runs",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_provision_run_logs_workspace_id_run_id_seq_from",
                table: "provision_run_logs",
                columns: new[] { "workspace_id", "run_id", "seq_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provision_run_steps_workspace_id_run_id_sequence",
                table: "provision_run_steps",
                columns: new[] { "workspace_id", "run_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_provision_runs_status_lease_expires_at",
                table: "provision_runs",
                columns: new[] { "status", "lease_expires_at" });

            migrationBuilder.CreateIndex(
                name: "ix_provision_runs_workspace_id_queued_at",
                table: "provision_runs",
                columns: new[] { "workspace_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ux_provision_runs_active_server",
                table: "provision_runs",
                column: "server_id",
                unique: true,
                filter: "status IN ('queued', 'running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "provision_run_logs");

            migrationBuilder.DropTable(
                name: "provision_run_steps");

            migrationBuilder.DropTable(
                name: "provision_runs");
        }
    }
}
