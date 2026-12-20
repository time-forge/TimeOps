using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspaceVariables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "secret_id",
                table: "secret_apply_items",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "variable_id",
                table: "secret_apply_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "variable_refs_json",
                table: "docker_applications",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "variable_values_json",
                table: "docker_application_runs",
                type: "character varying(3000000)",
                maxLength: 3000000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rendered_variable_refs_json",
                table: "applications",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "variable_refs_json",
                table: "applications",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "variable_values_json",
                table: "application_runs",
                type: "character varying(3000000)",
                maxLength: 3000000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "workspace_variables",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    value = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    created_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_variables", x => x.id);
                    table.UniqueConstraint("ak_workspace_variable_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_workspace_variables_secret_groups_workspace_id_group_id",
                        columns: x => new { x.workspace_id, x.group_id },
                        principalTable: "secret_groups",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workspace_variables_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_secret_apply_items_workspace_id_variable_id",
                table: "secret_apply_items",
                columns: new[] { "workspace_id", "variable_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_secret_apply_items_one_source",
                table: "secret_apply_items",
                sql: "(secret_id IS NULL) <> (variable_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_variables_workspace_id_group_id_name",
                table: "workspace_variables",
                columns: new[] { "workspace_id", "group_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_variables_workspace_id_name",
                table: "workspace_variables",
                columns: new[] { "workspace_id", "name" });

            migrationBuilder.AddForeignKey(
                name: "fk_secret_apply_items_workspace_variable_workspace_id_variable",
                table: "secret_apply_items",
                columns: new[] { "workspace_id", "variable_id" },
                principalTable: "workspace_variables",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_secret_apply_items_workspace_variable_workspace_id_variable",
                table: "secret_apply_items");

            migrationBuilder.DropTable(
                name: "workspace_variables");

            migrationBuilder.DropIndex(
                name: "ix_secret_apply_items_workspace_id_variable_id",
                table: "secret_apply_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_secret_apply_items_one_source",
                table: "secret_apply_items");

            migrationBuilder.DropColumn(
                name: "variable_id",
                table: "secret_apply_items");

            migrationBuilder.DropColumn(
                name: "variable_refs_json",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "variable_values_json",
                table: "docker_application_runs");

            migrationBuilder.DropColumn(
                name: "rendered_variable_refs_json",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "variable_refs_json",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "variable_values_json",
                table: "application_runs");

            migrationBuilder.AlterColumn<Guid>(
                name: "secret_id",
                table: "secret_apply_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
