using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspaceKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "public_key",
                table: "credentials",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "credentials",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "imported");

            migrationBuilder.CreateIndex(
                name: "ux_credentials_workspace_key",
                table: "credentials",
                column: "workspace_id",
                unique: true,
                filter: "source = 'generated'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_credentials_workspace_key",
                table: "credentials");

            migrationBuilder.DropColumn(
                name: "public_key",
                table: "credentials");

            migrationBuilder.DropColumn(
                name: "source",
                table: "credentials");
        }
    }
}
