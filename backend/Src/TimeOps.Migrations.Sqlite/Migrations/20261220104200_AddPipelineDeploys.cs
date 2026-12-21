using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddPipelineDeploys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "approved_environments_json",
                table: "pipeline_runs",
                type: "TEXT",
                maxLength: 32000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "deploy_of_run_id",
                table: "pipeline_runs",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "approved_environments_json",
                table: "pipeline_runs");

            migrationBuilder.DropColumn(
                name: "deploy_of_run_id",
                table: "pipeline_runs");
        }
    }
}
