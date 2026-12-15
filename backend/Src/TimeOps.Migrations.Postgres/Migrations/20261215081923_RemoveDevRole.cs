using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeOps.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDevRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Seeding only adds roles. The foreign keys remove the grants (user_roles) with it.
            migrationBuilder.Sql("DELETE FROM roles WHERE normalized_name = 'DEV';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to restore: an older version seeds the role again on startup.
        }
    }
}
