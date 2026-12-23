using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <inheritdoc />
    public partial class SavingsPlaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Places",
                table: "BalanceChecks",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Places",
                table: "BalanceChecks");
        }
    }
}
