using System.Net;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    private sealed class ReportingClock(DateTime utc) : TimeProvider
    {
        public DateTime Utc { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => new(Utc, TimeSpan.Zero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task CheckoutDeliveryCollectionAndLaterRefund_ReconcileReportsAcrossCairoMidnight(int discount)
    {
        // Different future days isolate each case from other SQL integration tests.
        var day = new DateOnly(2090, 9, discount == 0 ? 24 : 27);
        var boundary = CairoCalendar.StartOfDate(day.AddDays(1));
        var clock = new ReportingClock(boundary.AddMinutes(-2));
        await using var factory = new Factory(fixture.ConnectionString, clock);
        var owner = await UserAsync(factory); var admin = await UserAsync(factory, AppRoles.Admin);
        using var buyer = Client(factory); using var reviewer = Client(factory);
        await LoginAsync(buyer, owner); await LoginAsync(reviewer, admin);
        await using var db = fixture.CreateContext();
        var product = new Product { Name = "Reconciliation merchandise", CategoryId = 1, Price = 600 };
        db.Products.Add(product);
        var code = "RECON-" + Guid.NewGuid().ToString("N");
        if (discount > 0) db.Promotions.Add(new Promotion
        {
            Kind = PromotionKind.Coupon, Code = code, Name = "Reconciliation discount",
            DiscountKind = DiscountKind.Fixed, Value = discount, Enabled = true
        });
        await db.SaveChangesAsync();
        var page = await buyer.GetStringAsync("/Cart");
        Assert.Equal(HttpStatusCode.OK, (await Post(buyer, "/Cart/AddToCart", page, new() { ["id"] = product.Id.ToString() })).StatusCode);
        page = await buyer.GetStringAsync("/Checkout");
        var checkout = new Dictionary<string, string>
        {
            ["Name"] = "Reconciliation customer", ["Phone"] = "01000000000", ["City"] = "Cairo", ["Area"] = "Test", ["Street"] = "Test", ["Building"] = "1",
            ["IdempotencyKey"] = Input(page, "IdempotencyKey"), ["ReviewedTotal"] = Input(page, "ReviewedTotal"),
            ["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId"), ["CouponCode"] = discount == 0 ? "" : code,
            ["Total"] = "1", ["DeliveryFee"] = "0", ["DiscountTotal"] = "99999"
        };
        HttpResponseMessage submitted;
        if (discount > 0)
        {
            var applied = await Post(buyer, "/Checkout/ApplyCoupon", page, checkout);
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
            page = await applied.Content.ReadAsStringAsync();
            checkout["ReviewedTotal"] = Input(page, "ReviewedTotal");
            checkout["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId");
            checkout["AppliedCouponCode"] = Input(page, "AppliedCouponCode");
        }
        submitted = await Post(buyer, "/Checkout/Submit", page, checkout);
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);
        var order = await db.Orders.AsNoTracking().Include(x => x.OrderItems).SingleAsync(x => x.UserId == owner.Id);
        Assert.Equal(615 - discount, order.Total); Assert.Equal(600, order.Subtotal);
        Assert.Equal(discount, order.DiscountTotal); Assert.Equal(15, order.DeliveryFee);
        Assert.Equal(OrderStatus.Pending, order.Status); Assert.Null(order.CompletedAtUtc);
        var reports = new CommerceReportService(db, clock);
        async Task AssertExcluded()
        {
            var report = await reports.GetAsync(day, day);
            Assert.Equal(1, report.OrdersPlaced); Assert.Equal(0, report.CompletedOrders);
            Assert.Equal(0, report.GrossSales); Assert.Equal(0, report.Discounts);
            Assert.Equal(0, report.NetSales); Assert.Equal(0, report.AverageOrder); Assert.Equal(0, report.DeliveryCollected);
        }
        await AssertExcluded();
        foreach (var status in new[] { OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Delivered })
        {
            page = await reviewer.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(reviewer, "/Admin/Orders/UpdateStatus", page, new()
            { ["id"] = order.Id.ToString(), ["status"] = ((int)status).ToString(), ["rowVersion"] = Input(page, "rowVersion") })).StatusCode);
            var state = await db.Orders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
            Assert.Equal(status, state.Status); Assert.Null(state.PaidAtUtc); Assert.Null(state.CompletedAtUtc);
            await AssertExcluded();
        }
        page = await reviewer.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
        Assert.Contains("data-order-completion=\"awaiting-collection\"", page);
        Assert.Contains("href=\"#collection\"", page);
        var uncollected = WebUtility.HtmlDecode(await reviewer.GetStringAsync($"/Admin/Orders?orderNumber={order.Id}&status=Delivered&collection=Unconfirmed"));
        Assert.Contains("بانتظار التحصيل — غير محتسب في المبيعات", uncollected);
        // Collection at exactly midnight belongs to the new day, even though creation/delivery were yesterday.
        clock.Utc = boundary;
        Assert.Equal(HttpStatusCode.Redirect, (await Post(reviewer, "/Admin/Orders/ConfirmCollection", page, new()
        { ["id"] = order.Id.ToString(), ["rowVersion"] = Input(page, "rowVersion"), ["CollectedAmount"] = "1" })).StatusCode);
        var completed = await db.Orders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
        Assert.Equal(boundary, completed.PaidAtUtc); Assert.Equal(boundary, completed.CompletedAtUtc);
        Assert.Equal(boundary.AddMinutes(-2), completed.CreatedAt);
        Assert.Equal(completed.Total, completed.CollectedAmount);
        await AssertExcluded();
        var today = reports.Range("day", null, null);
        Assert.Equal(day.AddDays(1), today.From);
        var sales = await reports.GetAsync(today.From, today.Through);
        Assert.Equal(0, sales.OrdersPlaced); Assert.Equal(1, sales.CompletedOrders);
        Assert.Equal(600, sales.GrossSales); Assert.Equal(discount, sales.Discounts);
        Assert.Equal(600 - discount, sales.NetSales); Assert.Equal(600 - discount, sales.AverageOrder);
        Assert.Equal(15, sales.DeliveryCollected); Assert.Equal(sales.NetSales, sales.Departments.Sum(x => x.Net));
        var reportPage = WebUtility.HtmlDecode(await reviewer.GetStringAsync("/Admin/Reports?period=day"));
        Assert.Contains("data-metric=\"completed\">1</strong>", reportPage);
        Assert.Matches("data-metric=\"gross\">600[.,٫]00", reportPage);
        Assert.Matches("data-metric=\"net\">" + (600 - discount) + "[.,٫]00", reportPage);
        Assert.DoesNotContain("اتجاه المبيعات", WebUtility.HtmlDecode(reportPage));
        Assert.DoesNotContain("trend-", reportPage);
        page = await reviewer.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
        Assert.Contains("data-order-completion=\"completed\"", page);
        Assert.Contains("from=" + day.AddDays(1).ToString("yyyy-MM-dd"), page);
        Assert.Contains("مكتمل (تسليم وتحصيل)", WebUtility.HtmlDecode(await reviewer.GetStringAsync($"/Admin/Orders?orderNumber={order.Id}&collection=Completed")));
        // Refunds use their own disbursement day and never rewrite the original sale/AOV.
        clock.Utc = CairoCalendar.StartOfDate(day.AddDays(2)).AddHours(1);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(reviewer, "/Admin/Refunds/Request", page, new()
        {
            ["OrderId"] = order.Id.ToString(), ["IdempotencyKey"] = Guid.NewGuid().ToString("N"), ["Reason"] = "Reconciliation refund",
            ["DeliveryAmount"] = "5", ["Items[0].OrderItemId"] = order.OrderItems[0].Id.ToString(), ["Items[0].Amount"] = "100"
        })).StatusCode);
        var refund = await db.Refunds.AsNoTracking().SingleAsync(x => x.OrderId == order.Id);
        Assert.Equal(0, (await reports.GetAsync(day.AddDays(2), day.AddDays(2))).MerchandiseRefunds);
        page = await reviewer.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(reviewer, "/Admin/Refunds/Decide", page, new()
        {
            ["orderId"] = order.Id.ToString(), ["refundId"] = refund.Id.ToString(), ["complete"] = "true",
            ["reference"] = Guid.NewGuid().ToString("N"), ["rowVersion"] = Convert.ToBase64String(refund.RowVersion)
        })).StatusCode);
        var refunded = await reports.GetAsync(day.AddDays(2), day.AddDays(2));
        Assert.Equal(0, refunded.CompletedOrders); Assert.Equal(100, refunded.MerchandiseRefunds);
        Assert.Equal(-100, refunded.NetSales); Assert.Equal(5, refunded.DeliveryRefunded); Assert.Equal(0, refunded.AverageOrder);
        var original = await reports.GetAsync(day.AddDays(1), day.AddDays(1));
        Assert.Equal(sales.NetSales, original.NetSales); Assert.Equal(sales.AverageOrder, original.AverageOrder);
    }
}
