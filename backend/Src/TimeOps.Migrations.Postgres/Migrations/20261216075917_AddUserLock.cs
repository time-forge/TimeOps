using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddUserLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "locked_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "locked_at",
                table: "users");
        }
    }
}
