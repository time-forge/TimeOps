using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerComposeProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "compose_project",
                table: "docker_applications",
                type: "character varying(63)",
                maxLength: 63,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "compose_project",
                table: "docker_application_runs",
                type: "character varying(63)",
                maxLength: 63,
                nullable: false,
                defaultValue: "");

            // Existing applications keep their project (= name): their containers and volumes stay theirs.
            migrationBuilder.Sql("UPDATE docker_applications SET compose_project = name;");
            migrationBuilder.Sql("UPDATE docker_application_runs SET compose_project = app_name;");

            migrationBuilder.CreateIndex(
                name: "ix_docker_applications_docker_host_id_compose_project",
                table: "docker_applications",
                columns: new[] { "docker_host_id", "compose_project" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_docker_applications_docker_host_id_compose_project",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "compose_project",
                table: "docker_applications");

            migrationBuilder.DropColumn(
                name: "compose_project",
                table: "docker_application_runs");
        }
    }
}
