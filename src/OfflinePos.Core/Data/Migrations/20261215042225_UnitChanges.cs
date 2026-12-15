using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class UnitChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnitSymbol",
                table: "PurchaseLines",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ItemUnitChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FromUnit = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    ToUnit = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Factor = table.Column<decimal>(type: "TEXT", nullable: false),
                    StockBefore = table.Column<decimal>(type: "TEXT", nullable: false),
                    StockAfter = table.Column<decimal>(type: "TEXT", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemUnitChanges", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ItemUnitChanges_ItemId_Date",
                table: "ItemUnitChanges",
                columns: new[] { "ItemId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItemUnitChanges");

            migrationBuilder.DropColumn(
                name: "UnitSymbol",
                table: "PurchaseLines");
        }
    }
}
