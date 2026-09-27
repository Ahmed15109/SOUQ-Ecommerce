using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Options;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public class ReportAndOriginTests(SqlServerFixture fixture)
{
    [Fact]
    public void PublicAccountLinks_UseConfiguredOrigin_AndEncodeTokens()
    {
        var urls = new PublicUrlService(Microsoft.Extensions.Options.Options.Create(new ShopSettings()));
        var link = urls.AccountLink("ResetPassword", new Dictionary<string, string?> { ["token"] = "a+b&c", ["email"] = "test@example.test" });
        Assert.StartsWith("https://marketalbaraka.com/Account/ResetPassword?", link);
        Assert.Contains("a%2Bb%26c", link);
        Assert.False(PublicUrlService.ValidOrigin("https://marketalbaraka.com@evil.test/path"));
    }

    [Fact]
    public void CairoDates_AccountForDstAndExclusiveNextDayBoundary()
    {
        var date = new DateOnly(2026, 4, 24);
        var start = CairoCalendar.StartOfDate(date);
        var next = CairoCalendar.StartOfDate(date.AddDays(1));
        Assert.Equal(date, DateOnly.FromDateTime(CairoCalendar.FromUtc(start)));
        Assert.InRange((next - start).TotalHours, 23d, 25d);
        foreach (var boundary in new[] { new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), new DateOnly(2026, 12, 31), new DateOnly(2026, 10, 30) })
        {
            var utc = CairoCalendar.StartOfDate(boundary);
            Assert.Equal(boundary, DateOnly.FromDateTime(CairoCalendar.FromUtc(utc)));
            Assert.Equal(boundary.AddDays(-1), DateOnly.FromDateTime(CairoCalendar.FromUtc(utc.AddTicks(-1))));
        }
    }

    [Fact]
    public async Task Reports_QuerySql_KeepOlderOrderRefundsInRefundPeriod_AndUseSnapshots()
    {
        var user = await fixture.AddUserAsync();
        var day = new DateOnly(2040, 2, 5);
        var completed = CairoCalendar.StartOfDate(day).AddHours(12);
        await using var db = fixture.CreateContext();
        var order = new Order
        {
            UserId = user.Id, FullName = "Report", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1",
            Status = OrderStatus.Delivered, Subtotal = 200, DiscountTotal = 20, DeliveryFee = 15, Total = 195, CollectedAmount = 195,
            PricingVersion = 1, CreatedAt = completed.AddDays(-1), DeliveredAtUtc = completed, PaidAtUtc = completed, CompletedAtUtc = completed,
            OrderItems = [new OrderItem { ProductId = 999998, ProductName = "Original name", CategoryIdSnapshot = 7, CategoryNameSnapshot = "Original category", UnitPrice = 100, Quantity = 1, LineTotal = 100, DiscountAmount = 10 },
                new OrderItem { ProductId = 999997, ProductName = "Legacy category", UnitPrice = 100, Quantity = 1, LineTotal = 100, DiscountAmount = 10 }]
        };
        db.Orders.Add(order); await db.SaveChangesAsync();
        var service = new CommerceReportService(db, TimeProvider.System);
        var sales = await service.GetAsync(day, day);
        Assert.Equal(1, sales.CompletedOrders); Assert.Equal(200, sales.GrossSales); Assert.Equal(180, sales.NetSales);
        Assert.Equal(1, sales.FirstPurchasers); Assert.Equal(0, sales.ReturningPurchasers); Assert.Equal(0, sales.NewRegistrations);
        Assert.Equal(180, sales.Departments.Sum(x => x.Net));
        Assert.Equal(20, sales.Discounts); Assert.Equal(180, sales.AverageOrder); Assert.Equal(15, sales.DeliveryCollected);
        Assert.Contains(sales.Departments, x => x.Name == "Unknown / Legacy");
        db.Orders.Add(new Order { UserId = user.Id, FullName = "Legacy", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1", Status = OrderStatus.Delivered, CreatedAt = completed.AddYears(-1), Subtotal = 100, DeliveryFee = 15, Total = 115 });
        await db.SaveChangesAsync();
        var unknown = await service.GetAsync(day, day);
        Assert.Equal(0, unknown.FirstPurchasers); Assert.Equal(1, unknown.PurchasersWithUnknownHistory); Assert.Equal(0, unknown.ReturningPurchasers);
        var refundTime = CairoCalendar.StartOfDate(day.AddDays(1)).AddHours(12);
        db.Refunds.Add(new Refund { OrderId = order.Id, State = RefundState.Completed, MerchandiseAmount = 90, RequestedBy = "admin", CompletedBy = "admin", Reason = "Test", IdempotencyKey = Guid.NewGuid().ToString("N"), DisbursementReference = Guid.NewGuid().ToString("N"), RequestedAtUtc = refundTime, CompletedAtUtc = refundTime,
            Items = [new RefundItem { OrderItemId = order.OrderItems[0].Id, Amount = 90 }] });
        await db.SaveChangesAsync();
        var refunds = await service.GetAsync(day.AddDays(1), day.AddDays(1));
        Assert.Equal(0, refunds.CompletedOrders); Assert.Equal(-90, refunds.NetSales); Assert.Equal(-90, refunds.Departments.Sum(x => x.Net));
        Assert.Equal(90, refunds.MerchandiseRefunds); Assert.Equal(0, refunds.AverageOrder);
        var products = await service.ProductsAsync(day.AddDays(1), day.AddDays(1), 1);
        Assert.Single(products.Items); Assert.Equal("Original name", products.Items[0].Name); Assert.Equal(-90, products.Items[0].Net);
        var customers = await service.CustomersAsync(1);
        Assert.True(customers.TotalCount > 0);
    }

    [Fact]
    public async Task DailyReports_UseCairoDstDaysAndReconcileEveryFinancialMetric()
    {
        var day = new DateOnly(2070, 4, 25);
        // Exercise the last Friday in April (the Cairo DST boundary), including its shortened day.
        while (day.DayOfWeek != DayOfWeek.Friday) day = day.AddDays(1);
        var start = CairoCalendar.StartOfDate(day);
        var next = CairoCalendar.StartOfDate(day.AddDays(1));
        await using var db = fixture.CreateContext();
        foreach (var instant in new[] { start, next.AddSeconds(-1), next })
        {
            db.Orders.Add(new Order
            {
                FullName = "DST report", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1",
                CreatedAt = instant, Status = OrderStatus.Delivered, PricingVersion = 1,
                Subtotal = 100, DiscountTotal = 10, DeliveryFee = 15, Total = 105, CollectedAmount = 105,
                PaidAtUtc = instant, DeliveredAtUtc = instant, CompletedAtUtc = instant
            });
        }
        await db.SaveChangesAsync();
        var service = new CommerceReportService(db, TimeProvider.System);
        var report = await service.GetAsync(day, day.AddDays(1));
        var first = await service.GetAsync(day, day);
        var second = await service.GetAsync(day.AddDays(1), day.AddDays(1));
        Assert.Equal(2, first.CompletedOrders); Assert.Equal(1, second.CompletedOrders);
        Assert.Equal(180, first.NetSales); Assert.Equal(90, second.NetSales);
        Assert.Equal(report.GrossSales, first.GrossSales + second.GrossSales);
        Assert.Equal(report.Discounts, first.Discounts + second.Discounts);
        Assert.Equal(report.MerchandiseRefunds, first.MerchandiseRefunds + second.MerchandiseRefunds);
        Assert.Equal(report.NetSales, first.NetSales + second.NetSales);
        Assert.Equal(report.CompletedOrders, first.CompletedOrders + second.CompletedOrders);
    }
}
