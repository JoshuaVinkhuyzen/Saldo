using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <inheritdoc />
    public partial class ValuationSubcategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_CategoryId_Date",
                table: "PortfolioValuations");

            migrationBuilder.AddColumn<int>(
                name: "SubcategoryId",
                table: "PortfolioValuations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_CategoryId_SubcategoryId_Date",
                table: "PortfolioValuations",
                columns: new[] { "CategoryId", "SubcategoryId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_SubcategoryId",
                table: "PortfolioValuations",
                column: "SubcategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_PortfolioValuations_Subcategories_SubcategoryId",
                table: "PortfolioValuations",
                column: "SubcategoryId",
                principalTable: "Subcategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PortfolioValuations_Subcategories_SubcategoryId",
                table: "PortfolioValuations");

            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_CategoryId_SubcategoryId_Date",
                table: "PortfolioValuations");

            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_SubcategoryId",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "SubcategoryId",
                table: "PortfolioValuations");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_CategoryId_Date",
                table: "PortfolioValuations",
                columns: new[] { "CategoryId", "Date" },
                unique: true);
        }
    }
}
