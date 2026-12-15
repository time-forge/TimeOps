using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddRolePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Left over from a downgrade; no member points at them yet.
            migrationBuilder.Sql("DELETE FROM roles WHERE normalized_name IN ('ADMIN', 'USER');");

            migrationBuilder.InsertData(
                table: "roles",
                columns: new[] { "id", "concurrency_stamp", "name", "normalized_name" },
                values: new object[,]
                {
                    { new Guid("019b2000-0000-7000-8000-000000000001"), "019b2000-0000-7000-8000-000000000001", "admin", "ADMIN" },
                    { new Guid("019b2000-0000-7000-8000-000000000002"), "019b2000-0000-7000-8000-000000000002", "user", "USER" }
                });

            migrationBuilder.CreateTable(
                name: "role_permissions",
                columns: table => new
                {
                    role_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    permission = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_permissions", x => new { x.role_id, x.permission });
                    table.ForeignKey(
                        name: "fk_role_permissions_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // What a user could be trusted with by default: run what an admin configured. Inserted once, here: a grant removed
            // later must not come back.
            migrationBuilder.InsertData(
                table: "role_permissions",
                columns: new[] { "role_id", "permission" },
                values: new object[,]
                {
                    { new Guid("019b2000-0000-7000-8000-000000000002"), "apps.deploy" },
                    { new Guid("019b2000-0000-7000-8000-000000000002"), "builds.run" }
                });

            migrationBuilder.AddColumn<Guid>(
                name: "role_id",
                table: "workspace_members",
                type: "TEXT",
                nullable: true);

            // Members keep their role: copied by name before the old column goes.
            migrationBuilder.Sql(
                "UPDATE workspace_members SET role_id = (SELECT r.id FROM roles r WHERE r.name = workspace_members.role);");

            migrationBuilder.AlterColumn<Guid>(
                name: "role_id",
                table: "workspace_members",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.DropCheckConstraint(
                name: "ck_workspace_members_role",
                table: "workspace_members");

            migrationBuilder.DropColumn(
                name: "role",
                table: "workspace_members");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_members_role_id",
                table: "workspace_members",
                column: "role_id");

            migrationBuilder.AddForeignKey(
                name: "fk_workspace_members_roles_role_id",
                table: "workspace_members",
                column: "role_id",
                principalTable: "roles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The rows "admin" and "user" stay in roles, unused by the older version; Up removes them before adding its own.
            // First, before SQLite has a rebuild of the table pending.
            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "workspace_members",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE workspace_members SET role = (SELECT r.name FROM roles r WHERE r.id = workspace_members.role_id);");

            migrationBuilder.DropForeignKey(
                name: "fk_workspace_members_roles_role_id",
                table: "workspace_members");

            migrationBuilder.DropTable(
                name: "role_permissions");

            migrationBuilder.DropIndex(
                name: "ix_workspace_members_role_id",
                table: "workspace_members");

            migrationBuilder.AlterColumn<string>(
                name: "role",
                table: "workspace_members",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.DropColumn(
                name: "role_id",
                table: "workspace_members");

            migrationBuilder.AddCheckConstraint(
                name: "ck_workspace_members_role",
                table: "workspace_members",
                sql: "role IN ('admin', 'user')");
        }
    }
}
