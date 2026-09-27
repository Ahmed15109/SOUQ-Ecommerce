using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EcommerceApp.Migrations
{
    /// <inheritdoc />
    public partial class AlBarakaCommerceLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CollectedAmount",
                table: "Orders",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CompletedAtUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredAtUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountTotal",
                table: "Orders",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAtUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PricingVersion",
                table: "Orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StudentIdentityId",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CategoryIdSnapshot",
                table: "OrderItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CategoryNameSnapshot",
                table: "OrderItems",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AuditEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    EntityId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Promotions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DiscountKind = table.Column<int>(type: "int", nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MinimumSubtotal = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaximumDiscount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    GlobalLimit = table.Column<int>(type: "int", nullable: true),
                    PerCustomerLimit = table.Column<int>(type: "int", nullable: true),
                    Audience = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Promotions", x => x.Id);
                    table.CheckConstraint("CK_Promotion_Kind", "([Kind] = 0 AND [Id] = 1 AND [Code] IS NULL AND [DiscountKind] = 0 AND [Value] = 10) OR ([Kind] = 1 AND [Code] IS NOT NULL)");
                    table.CheckConstraint("CK_Promotion_Limits", "([GlobalLimit] IS NULL OR [GlobalLimit] > 0) AND ([PerCustomerLimit] IS NULL OR [PerCustomerLimit] > 0) AND ([StartsAtUtc] IS NULL OR [EndsAtUtc] IS NULL OR [EndsAtUtc] > [StartsAtUtc])");
                    table.CheckConstraint("CK_Promotion_Value", "[Value] > 0 AND [DiscountKind] IN (0,1) AND ([DiscountKind] <> 0 OR [Value] <= 100) AND [MinimumSubtotal] >= 0 AND ([MaximumDiscount] IS NULL OR [MaximumDiscount] > 0)");
                });

            migrationBuilder.CreateTable(
                name: "Refunds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    MerchandiseAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    DeliveryAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    CompletedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DisbursementReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Refunds", x => x.Id);
                    table.CheckConstraint("CK_Refund_Amounts", "[State] IN (0,1,2) AND [MerchandiseAmount] >= 0 AND [DeliveryAmount] >= 0 AND [MerchandiseAmount] + [DeliveryAmount] > 0 AND ([State] <> 1 OR ([CompletedAtUtc] IS NOT NULL AND [DisbursementReference] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_Refunds_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentApplications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProtectedStudentNumber = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    DocumentKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    State = table.Column<int>(type: "int", nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RetentionHold = table.Column<bool>(type: "bit", nullable: false),
                    HoldReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EvidenceDeletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentApplications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentApplications_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentIdentities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CurrentUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsVerified = table.Column<bool>(type: "bit", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentIdentities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentIdentities_AspNetUsers_CurrentUserId",
                        column: x => x.CurrentUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentKeyMetadata",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    KeyDigest = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentKeyMetadata", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PromotionCustomers",
                columns: table => new
                {
                    PromotionId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromotionCustomers", x => new { x.PromotionId, x.UserId });
                    table.ForeignKey(
                        name: "FK_PromotionCustomers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PromotionCustomers_Promotions_PromotionId",
                        column: x => x.PromotionId,
                        principalTable: "Promotions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RefundItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RefundId = table.Column<int>(type: "int", nullable: false),
                    OrderItemId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefundItems", x => x.Id);
                    table.CheckConstraint("CK_RefundItem_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_RefundItems_OrderItems_OrderItemId",
                        column: x => x.OrderItemId,
                        principalTable: "OrderItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RefundItems_Refunds_RefundId",
                        column: x => x.RefundId,
                        principalTable: "Refunds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrderPromotions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    PromotionId = table.Column<int>(type: "int", nullable: false),
                    CustomerKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StudentIdentityId = table.Column<int>(type: "int", nullable: true),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    CodeSnapshot = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    NameSnapshot = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DiscountKind = table.Column<int>(type: "int", nullable: false),
                    ValueSnapshot = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    ReservedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ConsumedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReleasedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReleaseReason = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderPromotions", x => x.Id);
                    table.CheckConstraint("CK_Redemption_State", "[State] IN (0,1,2) AND [DiscountAmount] > 0 AND ([Kind] <> 0 OR [StudentIdentityId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_OrderPromotions_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderPromotions_Promotions_PromotionId",
                        column: x => x.PromotionId,
                        principalTable: "Promotions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderPromotions_StudentIdentities_StudentIdentityId",
                        column: x => x.StudentIdentityId,
                        principalTable: "StudentIdentities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Promotions",
                columns: new[] { "Id", "Audience", "Code", "CreatedAtUtc", "DiscountKind", "Enabled", "EndsAtUtc", "GlobalLimit", "Kind", "MaximumDiscount", "MinimumSubtotal", "Name", "PerCustomerLimit", "StartsAtUtc", "Value" },
                values: new object[] { 1, 1, null, new DateTime(2026, 9, 23, 0, 0, 0, 0, DateTimeKind.Utc), 0, true, null, null, 0, null, 0m, "خصم الطلاب 10%", null, null, 10m });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompletedAtUtc",
                table: "Orders",
                column: "CompletedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_StudentIdentityId",
                table: "Orders",
                column: "StudentIdentityId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_UserId_CompletedAtUtc",
                table: "Orders",
                columns: new[] { "UserId", "CompletedAtUtc" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Order_FinancialSnapshot",
                table: "Orders",
                sql: "[PricingVersion] = 0 OR ([Subtotal] >= 0 AND [DiscountTotal] >= 0 AND [DiscountTotal] <= [Subtotal] AND [DeliveryFee] = 15 AND [Total] = [Subtotal] - [DiscountTotal] + [DeliveryFee] AND ([CollectedAmount] IS NULL OR [CollectedAmount] = [Total]) AND ([CompletedAtUtc] IS NULL OR ([Status] = 3 AND [PaidAtUtc] IS NOT NULL AND [DeliveredAtUtc] IS NOT NULL AND [CollectedAmount] IS NOT NULL)))");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_CategoryIdSnapshot_OrderId",
                table: "OrderItems",
                columns: new[] { "CategoryIdSnapshot", "OrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_ProductId_OrderId",
                table: "OrderItems",
                columns: new[] { "ProductId", "OrderId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItem_Discount",
                table: "OrderItems",
                sql: "[DiscountAmount] >= 0 AND [DiscountAmount] <= [LineTotal]");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_CreatedAtUtc",
                table: "AspNetUsers",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_ActorId_AtUtc",
                table: "AuditEvents",
                columns: new[] { "ActorId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_EntityType_EntityId_AtUtc",
                table: "AuditEvents",
                columns: new[] { "EntityType", "EntityId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderPromotions_OrderId",
                table: "OrderPromotions",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderPromotions_PromotionId_CustomerKey_State",
                table: "OrderPromotions",
                columns: new[] { "PromotionId", "CustomerKey", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderPromotions_PromotionId_State",
                table: "OrderPromotions",
                columns: new[] { "PromotionId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderPromotions_StudentIdentityId_State",
                table: "OrderPromotions",
                columns: new[] { "StudentIdentityId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionCustomers_UserId",
                table: "PromotionCustomers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Promotions_Code",
                table: "Promotions",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RefundItems_OrderItemId",
                table: "RefundItems",
                column: "OrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_RefundItems_RefundId_OrderItemId",
                table: "RefundItems",
                columns: new[] { "RefundId", "OrderItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_CompletedAtUtc",
                table: "Refunds",
                column: "CompletedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_DisbursementReference",
                table: "Refunds",
                column: "DisbursementReference",
                unique: true,
                filter: "[DisbursementReference] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_OrderId_IdempotencyKey",
                table: "Refunds",
                columns: new[] { "OrderId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_OrderId_State",
                table: "Refunds",
                columns: new[] { "OrderId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_Fingerprint",
                table: "StudentApplications",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_State_SubmittedAtUtc",
                table: "StudentApplications",
                columns: new[] { "State", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_UserId",
                table: "StudentApplications",
                column: "UserId",
                unique: true,
                filter: "[State] = 0 AND [UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StudentIdentities_CurrentUserId",
                table: "StudentIdentities",
                column: "CurrentUserId",
                unique: true,
                filter: "[CurrentUserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StudentIdentities_Fingerprint",
                table: "StudentIdentities",
                column: "Fingerprint",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_StudentIdentities_StudentIdentityId",
                table: "Orders",
                column: "StudentIdentityId",
                principalTable: "StudentIdentities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_StudentIdentities_StudentIdentityId",
                table: "Orders");

            migrationBuilder.DropTable(
                name: "AuditEvents");

            migrationBuilder.DropTable(
                name: "OrderPromotions");

            migrationBuilder.DropTable(
                name: "PromotionCustomers");

            migrationBuilder.DropTable(
                name: "RefundItems");

            migrationBuilder.DropTable(
                name: "StudentApplications");

            migrationBuilder.DropTable(
                name: "StudentKeyMetadata");

            migrationBuilder.DropTable(
                name: "StudentIdentities");

            migrationBuilder.DropTable(
                name: "Promotions");

            migrationBuilder.DropTable(
                name: "Refunds");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CompletedAtUtc",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_StudentIdentityId",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_UserId_CompletedAtUtc",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Order_FinancialSnapshot",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_CategoryIdSnapshot_OrderId",
                table: "OrderItems");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_ProductId_OrderId",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItem_Discount",
                table: "OrderItems");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_CreatedAtUtc",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CollectedAmount",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CompletedAtUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DeliveredAtUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountTotal",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PaidAtUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PricingVersion",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "StudentIdentityId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CategoryIdSnapshot",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "CategoryNameSnapshot",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "AspNetUsers");
        }
    }
}
