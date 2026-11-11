using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddClusterImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "api_server",
                table: "clusters",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "context_name",
                table: "clusters",
                type: "TEXT",
                maxLength: 253,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "insecure_tls",
                table: "clusters",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "kubeconfig_ciphertext",
                table: "clusters",
                type: "TEXT",
                maxLength: 64000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source", // existing clusters were created from a server
                table: "clusters",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "server");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "api_server",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "context_name",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "insecure_tls",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "kubeconfig_ciphertext",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "source",
                table: "clusters");
        }
    }
}
