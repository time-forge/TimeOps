using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerDomains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "public_ipv4",
                table: "docker_hosts",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "public_ipv6",
                table: "docker_hosts",
                type: "character varying(45)",
                maxLength: 45,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "route_sync_lease_expires_at",
                table: "docker_hosts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "route_sync_owner",
                table: "docker_hosts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "docker_applications",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "app");

            migrationBuilder.CreateTable(
                name: "docker_application_domains",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hostname = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    path = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    strip_path = table.Column<bool>(type: "boolean", nullable: false),
                    service = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    https = table.Column<bool>(type: "boolean", nullable: false),
                    redirect_to_id = table.Column<Guid>(type: "uuid", nullable: true),
                    generated = table.Column<bool>(type: "boolean", nullable: false),
                    dns_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dns_addresses = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    dns_checked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    route_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    route_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    route_synced_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cert_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cert_not_after = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cert_checked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    change_token = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_docker_application_domains", x => x.id);
                    table.ForeignKey(
                        name: "fk_docker_application_domains_docker_applications_workspace_id",
                        columns: x => new { x.workspace_id, x.docker_app_id },
                        principalTable: "docker_applications",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_docker_applications_proxy_host",
                table: "docker_applications",
                column: "docker_host_id",
                unique: true,
                filter: "role = 'proxy'");

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_domains_docker_host_id_hostname_path",
                table: "docker_application_domains",
                columns: new[] { "docker_host_id", "hostname", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_domains_route_status",
                table: "docker_application_domains",
                column: "route_status");

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_domains_workspace_id_docker_app_id",
                table: "docker_application_domains",
                columns: new[] { "workspace_id", "docker_app_id" });

            migrationBuilder.CreateIndex(
                name: "ix_docker_application_domains_workspace_id_hostname",
                table: "docker_application_domains",
                columns: new[] { "workspace_id", "hostname" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "docker_application_domains");

            migrationBuilder.DropIndex(
                name: "ux_docker_applications_proxy_host",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "public_ipv4",
                table: "docker_hosts");

            migrationBuilder.DropColumn(
                name: "public_ipv6",
                table: "docker_hosts");

            migrationBuilder.DropColumn(
                name: "route_sync_lease_expires_at",
                table: "docker_hosts");

            migrationBuilder.DropColumn(
                name: "route_sync_owner",
                table: "docker_hosts");

            migrationBuilder.DropColumn(
                name: "role",
                table: "docker_applications");
        }
    }
}
