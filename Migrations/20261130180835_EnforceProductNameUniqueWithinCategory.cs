using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace smart_inventory.Migrations
{
    /// <inheritdoc />
    public partial class EnforceProductNameUniqueWithinCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId_ProductName",
                table: "Products");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId_ProductName",
                table: "Products",
                columns: new[] { "CategoryId", "ProductName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId_ProductName",
                table: "Products");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId_ProductName",
                table: "Products",
                columns: new[] { "CategoryId", "ProductName" });
        }
    }
}
