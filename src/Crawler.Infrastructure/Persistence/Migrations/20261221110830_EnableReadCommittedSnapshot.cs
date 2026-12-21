using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crawler.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Turns on READ_COMMITTED_SNAPSHOT for the database (DESIGN.md section 3). Readers (the UI polling the job
    /// status) then read the last committed version of a row and never wait for the worker's writes, and the worker
    /// never waits for readers.
    /// </summary>
    /// <remarks>
    /// ALTER DATABASE can't run inside a transaction, so the statements use suppressTransaction. WITH ROLLBACK
    /// IMMEDIATE ends other open connections (it needs exclusive access to switch); the application reconnects.
    /// The API runs the migrations at startup, before the worker starts (depends_on in docker-compose.yml).
    /// The database name is not written in the migration: it is read with DB_NAME().
    /// </remarks>
    public partial class EnableReadCommittedSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(SetReadCommittedSnapshot("ON"), suppressTransaction: true);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(SetReadCommittedSnapshot("OFF"), suppressTransaction: true);

        // EXEC needs a variable: it does not accept a function call such as DB_NAME() in its argument.
        private static string SetReadCommittedSnapshot(string value) =>
            "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(DB_NAME())\n"
            + $"    + N' SET READ_COMMITTED_SNAPSHOT {value} WITH ROLLBACK IMMEDIATE'; EXEC(@sql);";
    }
}
