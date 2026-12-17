using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ItemLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cabin",
                table: "Items",
                type: "TEXT",
                maxLength: 20,
                nullable: true,
                collation: "NOCASE");

            migrationBuilder.AddColumn<string>(
                name: "Row",
                table: "Items",
                type: "TEXT",
                maxLength: 20,
                nullable: true,
                collation: "NOCASE");

            migrationBuilder.AddColumn<string>(
                name: "Shelf",
                table: "Items",
                type: "TEXT",
                maxLength: 20,
                nullable: true,
                collation: "NOCASE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Cabin",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Row",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Shelf",
                table: "Items");
        }
    }
}
