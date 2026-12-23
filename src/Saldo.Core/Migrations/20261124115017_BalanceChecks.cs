using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <inheritdoc />
    public partial class BalanceChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BalanceChecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Uid = table.Column<Guid>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BalanceChecks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceChecks_Date",
                table: "BalanceChecks",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BalanceChecks_Uid",
                table: "BalanceChecks",
                column: "Uid",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BalanceChecks");
        }
    }
}
