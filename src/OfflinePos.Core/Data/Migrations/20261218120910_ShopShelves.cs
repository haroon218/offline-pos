using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShopShelves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShopShelves",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false, collation: "NOCASE"),
                    Rows = table.Column<int>(type: "INTEGER", nullable: false),
                    Cabins = table.Column<int>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopShelves", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShopShelves_Name",
                table: "ShopShelves",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShopShelves");
        }
    }
}
