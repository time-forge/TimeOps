using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <summary>
    /// Every provisioning run executes its own YAML snapshot: <c>profile_yaml</c> becomes required. Runs queued before
    /// snapshots existed (development databases only, never released) are deleted with their steps and logs; children
    /// first and explicitly, because SQLite rebuilds the table with foreign keys off.
    /// </summary>
    public partial class RequireRunProfileSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM provision_run_logs WHERE run_id IN (SELECT id FROM provision_runs WHERE profile_yaml IS NULL);");
            migrationBuilder.Sql("DELETE FROM provision_run_steps WHERE run_id IN (SELECT id FROM provision_runs WHERE profile_yaml IS NULL);");
            migrationBuilder.Sql("DELETE FROM provision_runs WHERE profile_yaml IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "profile_yaml",
                table: "provision_runs",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "profile_yaml",
                table: "provision_runs",
                type: "character varying(64000)",
                maxLength: 64000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64000)",
                oldMaxLength: 64000);
        }
    }
}
