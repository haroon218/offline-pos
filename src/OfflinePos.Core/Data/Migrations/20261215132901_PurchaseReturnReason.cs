using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseReturnReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "PurchaseReturns",
                type: "TEXT",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Reason",
                table: "PurchaseReturns");
        }
    }
}
