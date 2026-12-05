using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "inputs_json",
                table: "docker_applications",
                type: "TEXT",
                maxLength: 8000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "template",
                table: "docker_applications",
                type: "TEXT",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "template_secrets_json",
                table: "docker_applications",
                type: "TEXT",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<int>(
                name: "template_version",
                table: "docker_applications",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "inputs_json",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "template",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "template_secrets_json",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "template_version",
                table: "docker_applications");
        }
    }
}
