using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDomainCertificateDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cert_error",
                table: "docker_application_domains",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cert_issuer",
                table: "docker_application_domains",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "cert_pending_since",
                table: "docker_application_domains",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cert_error",
                table: "docker_application_domains");

            migrationBuilder.DropColumn(
                name: "cert_issuer",
                table: "docker_application_domains");

            migrationBuilder.DropColumn(
                name: "cert_pending_since",
                table: "docker_application_domains");
        }
    }
}
