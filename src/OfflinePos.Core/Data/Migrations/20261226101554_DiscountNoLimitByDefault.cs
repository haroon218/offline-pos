using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePos.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class DiscountNoLimitByDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Items saved while "no discount" was the default now allow any discount (3 = Unlimited). Items with a set limit keep it.
            migrationBuilder.Sql("UPDATE Items SET MaxDiscountType = 3, MaxDiscountValue = 0 WHERE MaxDiscountType = 0;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
