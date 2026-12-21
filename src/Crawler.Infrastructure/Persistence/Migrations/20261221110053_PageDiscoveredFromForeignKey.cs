using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crawler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PageDiscoveredFromForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Pages_DiscoveredFromPageId",
                table: "Pages",
                column: "DiscoveredFromPageId");

            migrationBuilder.AddForeignKey(
                name: "FK_Pages_Pages_DiscoveredFromPageId",
                table: "Pages",
                column: "DiscoveredFromPageId",
                principalTable: "Pages",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pages_Pages_DiscoveredFromPageId",
                table: "Pages");

            migrationBuilder.DropIndex(
                name: "IX_Pages_DiscoveredFromPageId",
                table: "Pages");
        }
    }
}
