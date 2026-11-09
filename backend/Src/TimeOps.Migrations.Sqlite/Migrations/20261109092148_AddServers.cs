using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddServers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    type = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    secret_ciphertext = table.Column<string>(type: "TEXT", maxLength: 16000, nullable: false),
                    key_algorithm = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    key_fingerprint = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    last_used_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    created_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_credentials", x => x.id);
                    table.UniqueConstraint("ak_credentials_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_credentials_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "servers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    host = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    port = table.Column<int>(type: "INTEGER", nullable: false),
                    username = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    credential_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    host_key_algorithm = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    host_key_fingerprint = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    host_key_trusted_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    status_reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    facts_json = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    facts_gathered_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    latest_metrics_json = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    latest_metrics_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    last_connected_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    created_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_by = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_servers", x => x.id);
                    table.UniqueConstraint("ak_servers_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_servers_credentials_workspace_id_credential_id",
                        columns: x => new { x.workspace_id, x.credential_id },
                        principalTable: "credentials",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_servers_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "server_metric_samples",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    server_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sampled_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    cpu_percent = table.Column<double>(type: "REAL", nullable: false),
                    load1 = table.Column<double>(type: "REAL", nullable: false),
                    load5 = table.Column<double>(type: "REAL", nullable: false),
                    load15 = table.Column<double>(type: "REAL", nullable: false),
                    memory_used_bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    memory_total_bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    disk_used_bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    disk_total_bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    uptime_seconds = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_server_metric_samples", x => x.id);
                    table.ForeignKey(
                        name: "fk_server_metric_samples_servers_workspace_id_server_id",
                        columns: x => new { x.workspace_id, x.server_id },
                        principalTable: "servers",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_credentials_workspace_id_name",
                table: "credentials",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_server_metric_samples_sampled_at",
                table: "server_metric_samples",
                column: "sampled_at");

            migrationBuilder.CreateIndex(
                name: "ix_server_metric_samples_workspace_id_server_id_sampled_at",
                table: "server_metric_samples",
                columns: new[] { "workspace_id", "server_id", "sampled_at" });

            migrationBuilder.CreateIndex(
                name: "ix_servers_workspace_id_credential_id",
                table: "servers",
                columns: new[] { "workspace_id", "credential_id" });

            migrationBuilder.CreateIndex(
                name: "ix_servers_workspace_id_name",
                table: "servers",
                columns: new[] { "workspace_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "server_metric_samples");

            migrationBuilder.DropTable(
                name: "servers");

            migrationBuilder.DropTable(
                name: "credentials");
        }
    }
}
