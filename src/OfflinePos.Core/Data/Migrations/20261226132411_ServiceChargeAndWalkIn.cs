using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceChargeAndWalkIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedServiceCharge",
                table: "Sales",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ServiceCharge",
                table: "Sales",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ServiceNote",
                table: "Sales",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WalkInName",
                table: "Sales",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ServiceCharge",
                table: "SaleReturns",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReturnedServiceCharge",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ServiceCharge",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ServiceNote",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "WalkInName",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ServiceCharge",
                table: "SaleReturns");
        }
    }
}
