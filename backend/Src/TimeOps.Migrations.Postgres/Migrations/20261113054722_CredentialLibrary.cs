using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class CredentialLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The kind "password" became "username_password" (the credential library's kinds).
            migrationBuilder.Sql("UPDATE credentials SET type = 'username_password' WHERE type = 'password';");

            migrationBuilder.AddColumn<Guid>(
                name: "credential_id",
                table: "source_repositories",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "credentials",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "username",
                table: "credentials",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_source_repositories_workspace_id_credential_id",
                table: "source_repositories",
                columns: new[] { "workspace_id", "credential_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_source_repositories_credentials_workspace_id_credential_id",
                table: "source_repositories",
                columns: new[] { "workspace_id", "credential_id" },
                principalTable: "credentials",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE credentials SET type = 'password' WHERE type = 'username_password';");

            migrationBuilder.DropForeignKey(
                name: "fk_source_repositories_credentials_workspace_id_credential_id",
                table: "source_repositories");

            migrationBuilder.DropIndex(
                name: "ix_source_repositories_workspace_id_credential_id",
                table: "source_repositories");

            migrationBuilder.DropColumn(
                name: "credential_id",
                table: "source_repositories");

            migrationBuilder.DropColumn(
                name: "description",
                table: "credentials");

            migrationBuilder.DropColumn(
                name: "username",
                table: "credentials");
        }
    }
}
