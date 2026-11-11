using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Sqlite.Migrations
{
    /// <summary>
    /// Application YAML / values (and run snapshots) become <c>ISecretProtector</c> ciphertext. Columns are renamed, not
    /// recreated. No data is converted: the feature was never released, so a development row written before shows its
    /// source as unreadable (sourceUnreadable) until it is pasted again.
    /// </summary>
    public partial class EncryptAppSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQLite stores TEXT without a length: renaming keeps the data; the length lives in the model only.
            migrationBuilder.RenameColumn(
                name: "yaml",
                table: "applications",
                newName: "yaml_ciphertext");

            migrationBuilder.RenameColumn(
                name: "values_yaml",
                table: "applications",
                newName: "values_ciphertext");

            migrationBuilder.RenameColumn(
                name: "yaml",
                table: "application_runs",
                newName: "yaml_ciphertext");

            migrationBuilder.RenameColumn(
                name: "values_yaml",
                table: "application_runs",
                newName: "values_ciphertext");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Down keeps ciphertext in the renamed columns: decrypting needs the key ring, which a migration has not.
            migrationBuilder.RenameColumn(
                name: "yaml_ciphertext",
                table: "applications",
                newName: "yaml");

            migrationBuilder.RenameColumn(
                name: "values_ciphertext",
                table: "applications",
                newName: "values_yaml");

            migrationBuilder.RenameColumn(
                name: "yaml_ciphertext",
                table: "application_runs",
                newName: "yaml");

            migrationBuilder.RenameColumn(
                name: "values_ciphertext",
                table: "application_runs",
                newName: "values_yaml");
        }
    }
}
