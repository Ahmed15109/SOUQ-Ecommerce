using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public class MigrationRehearsalTests
{
    [Fact]
    public async Task ExistingOrderUpgrade_PreservesMoney_AndDoesNotInventHistory()
    {
        var legacy = new SqlServerFixture { InitialMigration = "20260726160347_AddOrderStatusConcurrency" };
        try
        {
            await legacy.InitializeAsync();
            await using var db = legacy.CreateContext();
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Orders (UserId,Status,FullName,Phone,City,Area,Street,Building,Notes,Subtotal,DeliveryFee,Total,CreatedAt,IdempotencyKey)
                VALUES (NULL,3,N'Legacy customer',N'01000000000',N'Cairo',N'Area',N'Street',N'1',N'',200,15,215,'2025-01-15T12:00:00',NULL);
                INSERT INTO OrderItems (OrderId,ProductId,ProductName,UnitPrice,Quantity,ImageUrl,LineTotal,SelectedWeightKg,SelectedPricePerKg,CuttingSelected,CuttingFeeApplied)
                SELECT TOP (1) Id,987654,N'Deleted historic product',200,1,N'',200,NULL,NULL,0,0 FROM Orders ORDER BY Id DESC;
                """);
            await db.Database.MigrateAsync();
            var order = await db.Orders.Include(x => x.OrderItems).SingleAsync();
            Assert.Equal(215, order.Total); Assert.Equal(200, order.Subtotal); Assert.Equal(0, order.DiscountTotal);
            Assert.Equal(OrderStatus.Delivered, order.Status); Assert.Equal(0, order.PricingVersion);
            Assert.Null(order.PaidAtUtc); Assert.Null(order.CompletedAtUtc); Assert.Null(order.DeliveredAtUtc);
            Assert.Equal(new DateTime(2025,1,15,12,0,0), order.CreatedAt);
            Assert.Null(order.OrderItems[0].CategoryIdSnapshot); Assert.Null(order.OrderItems[0].CategoryNameSnapshot);
            Assert.Equal("Deleted historic product", order.OrderItems[0].ProductName);
            Assert.False(await db.Refunds.AnyAsync()); Assert.False(await db.OrderPromotions.AnyAsync());
        }
        finally { await legacy.DisposeAsync(); }
    }
}
