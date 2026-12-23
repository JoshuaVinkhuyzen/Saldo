using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saldo.Core.Migrations
{
    /// <summary>
    /// Version 0.2. Gives every row an identity that holds across devices (Uid) and a change stamp,
    /// adds the list of rows deleted for good, marks opening balances, guards "one valuation per
    /// holding per day" for loose money too, and stops creating the "Uncategorized" category.
    /// The data statements are written by hand; they bring a 0.1 database along without loss.
    /// </summary>
    public partial class SyncIdentity : Migration
    {
        // A random version-4 UUID, written the way EF Core stores a Guid in SQLite: upper-case text.
        private const string NewUid =
            "hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || " +
            "substr('89AB', 1 + (abs(random()) % 4), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))";

        private const string NoUid = "'00000000-0000-0000-0000-000000000000'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_CategoryId_SubcategoryId_Date",
                table: "PortfolioValuations");

            // "Uncategorized" was created in every database and meant nothing. It goes where it
            // was never used (a new database included); a database that used it keeps it as an
            // ordinary category.
            migrationBuilder.Sql(
                """
                DELETE FROM "Categories"
                WHERE "Id" = 1 AND "Name" = 'Uncategorized' AND "PortfolioCategory" = 0
                  AND NOT EXISTS (SELECT 1 FROM "Entries" WHERE "CategoryId" = 1)
                  AND NOT EXISTS (SELECT 1 FROM "Subcategories" WHERE "CategoryId" = 1)
                  AND NOT EXISTS (SELECT 1 FROM "PortfolioValuations" WHERE "CategoryId" = 1);
                """);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedUtc",
                table: "Subcategories",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "Uid",
                table: "Subcategories",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedUtc",
                table: "PortfolioValuations",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "Uid",
                table: "PortfolioValuations",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "IsOpeningBalance",
                table: "Entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "Uid",
                table: "Entries",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedUtc",
                table: "Categories",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "Uid",
                table: "Categories",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedUtc",
                table: "AppSettings",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "HoldingKey",
                table: "PortfolioValuations",
                type: "INTEGER",
                nullable: false,
                computedColumnSql: "IFNULL(\"SubcategoryId\", 0)",
                stored: false);

            migrationBuilder.CreateTable(
                name: "DeletedRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Uid = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    DeletedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeletedRecords", x => x.Id);
                });

            // Existing rows: an identity each, and "last changed" starts at "created".
            foreach (var table in new[] { "Entries", "Categories", "Subcategories", "PortfolioValuations" })
            {
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Uid\" = {NewUid} WHERE \"Uid\" = {NoUid};");
            }

            foreach (var table in new[] { "Categories", "Subcategories", "PortfolioValuations" })
            {
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"ModifiedUtc\" = \"CreatedUtc\";");
            }

            // Version 0.1 booked an opening balance as an ordinary expense described "Opening
            // balance" on an Investment or Pension holding. Those are what the new flag is for.
            migrationBuilder.Sql(
                """
                UPDATE "Entries" SET "IsOpeningBalance" = 1
                WHERE "Description" = 'Opening balance' AND "Type" = 1
                  AND "CategoryId" IN (SELECT "Id" FROM "Categories" WHERE "PortfolioCategory" <> 0);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Subcategories_Uid",
                table: "Subcategories",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_CategoryId_HoldingKey_Date",
                table: "PortfolioValuations",
                columns: new[] { "CategoryId", "HoldingKey", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_Uid",
                table: "PortfolioValuations",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Entries_Uid",
                table: "Entries",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Categories_Uid",
                table: "Categories",
                column: "Uid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeletedRecords_Uid",
                table: "DeletedRecords",
                column: "Uid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeletedRecords");

            migrationBuilder.DropIndex(
                name: "IX_Subcategories_Uid",
                table: "Subcategories");

            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_CategoryId_HoldingKey_Date",
                table: "PortfolioValuations");

            migrationBuilder.DropIndex(
                name: "IX_PortfolioValuations_Uid",
                table: "PortfolioValuations");

            migrationBuilder.DropIndex(
                name: "IX_Entries_Uid",
                table: "Entries");

            migrationBuilder.DropIndex(
                name: "IX_Categories_Uid",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "HoldingKey",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "ModifiedUtc",
                table: "Subcategories");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Subcategories");

            migrationBuilder.DropColumn(
                name: "ModifiedUtc",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "PortfolioValuations");

            migrationBuilder.DropColumn(
                name: "IsOpeningBalance",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "ModifiedUtc",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "Uid",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "ModifiedUtc",
                table: "AppSettings");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioValuations_CategoryId_SubcategoryId_Date",
                table: "PortfolioValuations",
                columns: new[] { "CategoryId", "SubcategoryId", "Date" },
                unique: true);
        }
    }
}
