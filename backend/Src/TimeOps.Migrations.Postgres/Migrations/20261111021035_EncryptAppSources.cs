using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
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
            migrationBuilder.RenameColumn(
                name: "yaml",
                table: "applications",
                newName: "yaml_ciphertext");

            migrationBuilder.AlterColumn<string>(
                name: "yaml_ciphertext",
                table: "applications",
                type: "character varying(90000)",
                maxLength: 90000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "values_yaml",
                table: "applications",
                newName: "values_ciphertext");

            migrationBuilder.AlterColumn<string>(
                name: "values_ciphertext",
                table: "applications",
                type: "character varying(90000)",
                maxLength: 90000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "yaml",
                table: "application_runs",
                newName: "yaml_ciphertext");

            migrationBuilder.AlterColumn<string>(
                name: "yaml_ciphertext",
                table: "application_runs",
                type: "character varying(90000)",
                maxLength: 90000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "values_yaml",
                table: "application_runs",
                newName: "values_ciphertext");

            migrationBuilder.AlterColumn<string>(
                name: "values_ciphertext",
                table: "application_runs",
                type: "character varying(90000)",
                maxLength: 90000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Down keeps ciphertext in the renamed columns (decrypting needs the key ring, which a migration has not) and
            // narrows them back to 64000: it fails once a stored ciphertext is longer.
            migrationBuilder.RenameColumn(
                name: "yaml_ciphertext",
                table: "applications",
                newName: "yaml");

            migrationBuilder.AlterColumn<string>(
                name: "yaml",
                table: "applications",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(90000)",
                oldMaxLength: 90000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "values_ciphertext",
                table: "applications",
                newName: "values_yaml");

            migrationBuilder.AlterColumn<string>(
                name: "values_yaml",
                table: "applications",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(90000)",
                oldMaxLength: 90000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "yaml_ciphertext",
                table: "application_runs",
                newName: "yaml");

            migrationBuilder.AlterColumn<string>(
                name: "yaml",
                table: "application_runs",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(90000)",
                oldMaxLength: 90000,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "values_ciphertext",
                table: "application_runs",
                newName: "values_yaml");

            migrationBuilder.AlterColumn<string>(
                name: "values_yaml",
                table: "application_runs",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(90000)",
                oldMaxLength: 90000,
                oldNullable: true);
        }
    }
}
