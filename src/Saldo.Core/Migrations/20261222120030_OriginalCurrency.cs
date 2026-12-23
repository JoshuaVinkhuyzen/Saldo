using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <inheritdoc />
    public partial class OriginalCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "StartingBalances",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "StartingBalances",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "PortfolioValuations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "PortfolioValuations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "Entries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "Entries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "BalanceChecks",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "BalanceChecks",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "StartingBalances");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "StartingBalances");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "BalanceChecks");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "BalanceChecks");
        }
    }
}
