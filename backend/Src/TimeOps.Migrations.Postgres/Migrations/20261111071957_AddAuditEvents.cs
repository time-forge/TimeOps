using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    cluster_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    target_key = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    target_name = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    details = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_events", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_failures",
                table: "audit_events",
                columns: new[] { "workspace_id", "occurred_at" },
                filter: "outcome <> 'succeeded'");

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_occurred_at",
                table: "audit_events",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_workspace_id_actor_user_id_occurred_at",
                table: "audit_events",
                columns: new[] { "workspace_id", "actor_user_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_workspace_id_category_occurred_at",
                table: "audit_events",
                columns: new[] { "workspace_id", "category", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_workspace_id_cluster_id_occurred_at",
                table: "audit_events",
                columns: new[] { "workspace_id", "cluster_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_workspace_id_occurred_at_id",
                table: "audit_events",
                columns: new[] { "workspace_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_workspace_id_target_type_target_key_occurred_at",
                table: "audit_events",
                columns: new[] { "workspace_id", "target_type", "target_key", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_events");
        }
    }
}
