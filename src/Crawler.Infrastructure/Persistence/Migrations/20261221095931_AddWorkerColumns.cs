using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crawler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkerColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Edges points to PK_Pages, so SQL Server cannot drop the key before these foreign keys.
            migrationBuilder.DropForeignKey(name: "FK_Edges_Pages_ChildPageId", table: "Edges");
            migrationBuilder.DropForeignKey(name: "FK_Edges_Pages_ParentPageId", table: "Edges");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Pages",
                table: "Pages");

            migrationBuilder.DropIndex(
                name: "IX_Pages_JobId",
                table: "Pages");

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "Jobs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "AverageRatio",
                table: "Jobs",
                type: "decimal(5,4)",
                precision: 5,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LimitReached",
                table: "Jobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddPrimaryKey(
                name: "PK_Pages",
                table: "Pages",
                column: "Id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.CreateIndex(
                name: "CX_Pages_JobId_Id",
                table: "Pages",
                columns: new[] { "JobId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Edges_Pages_ChildPageId", table: "Edges", column: "ChildPageId",
                principalTable: "Pages", principalColumn: "Id");
            migrationBuilder.AddForeignKey(
                name: "FK_Edges_Pages_ParentPageId", table: "Edges", column: "ParentPageId",
                principalTable: "Pages", principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Edges points to PK_Pages, so SQL Server cannot drop the key before these foreign keys.
            migrationBuilder.DropForeignKey(name: "FK_Edges_Pages_ChildPageId", table: "Edges");
            migrationBuilder.DropForeignKey(name: "FK_Edges_Pages_ParentPageId", table: "Edges");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Pages",
                table: "Pages");

            migrationBuilder.DropIndex(
                name: "CX_Pages_JobId_Id",
                table: "Pages");

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "AverageRatio",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "LimitReached",
                table: "Jobs");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Pages",
                table: "Pages",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_Pages_JobId",
                table: "Pages",
                column: "JobId")
                .Annotation("SqlServer:Include", new[] { "NormalizedUrl", "Depth", "DomainLinkRatio", "DiscoveredFromPageId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Edges_Pages_ChildPageId", table: "Edges", column: "ChildPageId",
                principalTable: "Pages", principalColumn: "Id");
            migrationBuilder.AddForeignKey(
                name: "FK_Edges_Pages_ParentPageId", table: "Edges", column: "ParentPageId",
                principalTable: "Pages", principalColumn: "Id");
        }
    }
}
