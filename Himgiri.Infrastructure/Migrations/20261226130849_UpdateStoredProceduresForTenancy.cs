using Himgiri.Infrastructure.Database;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Himgiri.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UpdateStoredProceduresForTenancy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Drop legacy single-tenant overloads so Postgres cannot keep an un-scoped function callable.
            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS usp_GetItemsPaged(
                    VARCHAR, VARCHAR, VARCHAR, INT, INT, BOOLEAN, UUID, UUID, BOOLEAN, TIMESTAMPTZ, TIMESTAMPTZ, VARCHAR, BOOLEAN
                );
                DROP FUNCTION IF EXISTS usp_GetGradesPaged(VARCHAR, INT, INT);
                DROP FUNCTION IF EXISTS usp_GetCategoriesPaged(VARCHAR, INT, INT);
                """);

            migrationBuilder.Sql(SqlScriptReader.GetScript("usp_GetItemsPaged.sql"));
            migrationBuilder.Sql(SqlScriptReader.GetScript("usp_GetGradesPaged.sql"));
            migrationBuilder.Sql(SqlScriptReader.GetScript("usp_GetCategoriesPaged.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS usp_GetItemsPaged(
                    UUID, VARCHAR, VARCHAR, VARCHAR, INT, INT, BOOLEAN, UUID, UUID, BOOLEAN, TIMESTAMPTZ, TIMESTAMPTZ, VARCHAR, BOOLEAN, INT
                );
                DROP FUNCTION IF EXISTS usp_GetGradesPaged(UUID, VARCHAR, INT, INT);
                DROP FUNCTION IF EXISTS usp_GetCategoriesPaged(UUID, VARCHAR, INT, INT);
                """);
        }
    }
}
