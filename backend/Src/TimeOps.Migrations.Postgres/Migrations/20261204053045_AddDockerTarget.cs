using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerTarget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "docker_application_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    compose_ciphertext = table.Column<string>(type: "character varying(90000)", maxLength: 90000, nullable: false),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    triggered_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    owner_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    queued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: true),
                    error_message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    steps_json = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
                    containers_json = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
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
                    table.PrimaryKey("pk_docker_application_runs", x => x.id);
                    table.UniqueConstraint("ak_docker_application_runs_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_docker_application_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "docker_hosts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    docker_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    compose_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    uses_sudo = table.Column<bool>(type: "boolean", nullable: false),
                    checked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    check_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_docker_hosts", x => x.id);
                    table.UniqueConstraint("ak_docker_host_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_docker_hosts_servers_workspace_id_server_id",
                        columns: x => new { x.workspace_id, x.server_id },
                        principalTable: "servers",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_docker_hosts_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "docker_application_run_logs",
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
                    table.PrimaryKey("pk_docker_application_run_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_docker_application_run_logs_docker_application_runs_workspa",
                        columns: x => new { x.workspace_id, x.run_id },
                        principalTable: "docker_application_runs",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "docker_applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    compose_ciphertext = table.Column<string>(type: "character varying(90000)", maxLength: 90000, nullable: false),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    deployed = table.Column<bool>(type: "boolean", nullable: false),
                    last_applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    containers_json = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: false, defaultValue: "[]"),
                    containers_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_docker_applications", x => x.id);
                    table.UniqueConstraint("ak_docker_applications_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_docker_applications_docker_host_workspace_id_docker_host_id",
                        columns: x => new { x.workspace_id, x.docker_host_id },
                        principalTable: "docker_hosts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_docker_applications_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_run_logs_workspace_id_run_id_seq_from",
                table: "docker_application_run_logs",
                columns: new[] { "workspace_id", "run_id", "seq_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_runs_status_lease_expires_at",
                table: "docker_application_runs",
                columns: new[] { "status", "lease_expires_at" });

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_runs_workspace_id_app_id_queued_at",
                table: "docker_application_runs",
                columns: new[] { "workspace_id", "app_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_runs_workspace_id_queued_at",
                table: "docker_application_runs",
                columns: new[] { "workspace_id", "queued_at" });

            migrationBuilder.CreateIndex(
                name: "ux_docker_application_runs_active_host",
                table: "docker_application_runs",
                column: "docker_host_id",
                unique: true,
                filter: "status IN ('queued', 'running')");

            migrationBuilder.CreateIndex(
                name: "ix_docker_applications_workspace_id_docker_host_id_name",
                table: "docker_applications",
                columns: new[] { "workspace_id", "docker_host_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_docker_applications_workspace_id_name",
                table: "docker_applications",
                columns: new[] { "workspace_id", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_docker_hosts_workspace_id_name",
                table: "docker_hosts",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_docker_hosts_workspace_id_server_id",
                table: "docker_hosts",
                columns: new[] { "workspace_id", "server_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "docker_application_run_logs");

            migrationBuilder.DropTable(
                name: "docker_applications");

            migrationBuilder.DropTable(
                name: "docker_application_runs");

            migrationBuilder.DropTable(
                name: "docker_hosts");
        }
    }
}
