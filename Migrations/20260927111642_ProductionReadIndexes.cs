using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EcommerceApp.Migrations
{
    /// <inheritdoc />
    public partial class ProductionReadIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId",
                table: "Products");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId_Id",
                table: "Products",
                columns: new[] { "CategoryId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId_IsFeatured_Id",
                table: "Products",
                columns: new[] { "CategoryId", "IsFeatured", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Products_IsFeatured_Id",
                table: "Products",
                columns: new[] { "IsFeatured", "Id" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_PharmacyRequests_CreatedAt",
                table: "PharmacyRequests",
                column: "CreatedAt",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CreatedAt",
                table: "Orders",
                column: "CreatedAt",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_Status_CreatedAt",
                table: "Orders",
                columns: new[] { "Status", "CreatedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Addresses_UserId_Id",
                table: "Addresses",
                columns: new[] { "UserId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId_Id",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId_IsFeatured_Id",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_IsFeatured_Id",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_PharmacyRequests_CreatedAt",
                table: "PharmacyRequests");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CreatedAt",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_Status_CreatedAt",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Addresses_UserId_Id",
                table: "Addresses");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId",
                table: "Products",
                column: "CategoryId");
        }
    }
}
