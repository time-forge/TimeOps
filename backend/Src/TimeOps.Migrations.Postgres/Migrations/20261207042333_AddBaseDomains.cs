using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddBaseDomains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "base_domains",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    docker_host_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(189)", maxLength: 189, nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    dns_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dns_addresses_json = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    dns_checked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_base_domains", x => x.id);
                    table.CheckConstraint("ck_base_domains_one_target", "(docker_host_id IS NULL) <> (cluster_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_base_domains_cluster_workspace_id_cluster_id",
                        columns: x => new { x.workspace_id, x.cluster_id },
                        principalTable: "clusters",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_base_domains_docker_host_workspace_id_docker_host_id",
                        columns: x => new { x.workspace_id, x.docker_host_id },
                        principalTable: "docker_hosts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_base_domains_workspace_id_cluster_id_name",
                table: "base_domains",
                columns: new[] { "workspace_id", "cluster_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_base_domains_workspace_id_docker_host_id_name",
                table: "base_domains",
                columns: new[] { "workspace_id", "docker_host_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "base_domains");
        }
    }
}
