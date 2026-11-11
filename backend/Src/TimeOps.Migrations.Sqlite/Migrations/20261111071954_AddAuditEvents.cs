using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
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
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    workspace_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    category = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    action = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    outcome = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    actor_name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    cluster_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    target_type = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    target_key = table.Column<string>(type: "TEXT", maxLength: 600, nullable: false),
                    target_name = table.Column<string>(type: "TEXT", maxLength: 600, nullable: false),
                    details = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    trace_id = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true)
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
