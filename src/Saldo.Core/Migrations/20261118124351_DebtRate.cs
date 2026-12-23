using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <inheritdoc />
    public partial class DebtRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "YearlyRate",
                table: "Subcategories",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "YearlyRate",
                table: "Subcategories");
        }
    }
}
