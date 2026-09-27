using System.Net;
using System.Text.RegularExpressions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task AdminWorkspaces_FilterPaginateValidateAndPreserveRoleBoundaries()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var admin = await UserAsync(factory, AppRoles.Admin);
        var buyer = await UserAsync(factory);
        using var reviewer = Client(factory); using var customer = Client(factory); using var anonymous = Client(factory);
        await LoginAsync(reviewer, admin); await LoginAsync(customer, buyer);
        var marker = "UX-" + Guid.NewGuid().ToString("N");
        var day = new DateOnly(2068, 4, 27);
        var start = CairoCalendar.StartOfDate(day);
        await using var db = fixture.CreateContext();
        var orders = Enumerable.Range(0, 23).Select(i => new Order { FullName = marker, Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1", CreatedAt = start.AddMinutes(i), Status = i == 0 ? OrderStatus.Delivered : OrderStatus.Pending, Subtotal = 100, DeliveryFee = 15, Total = 115, UserId = buyer.Id }).ToArray();
        orders[1].Status = OrderStatus.Delivered;
        orders[1].PricingVersion = 1;
        orders[1].DeliveredAtUtc = orders[1].PaidAtUtc = orders[1].CompletedAtUtc = start.AddHours(2);
        orders[1].DiscountTotal = 10;
        orders[1].Total = 105; orders[1].CollectedAmount = 105;
        db.Orders.AddRange(orders); await db.SaveChangesAsync();
        var query = $"customer={marker}&from=2068-04-27&through=2068-04-27";
        var html = await reviewer.GetStringAsync("/Admin/Orders?" + query);
        Assert.Equal(20, Regex.Matches(html, "data-order-id=").Count);
        Assert.Contains("page=2", WebUtility.HtmlDecode(html));
        Assert.Contains("customer=" + marker, WebUtility.HtmlDecode(html));
        Assert.True((await reviewer.GetAsync("/Admin/Orders")).Headers.CacheControl?.NoStore);
        var second = await reviewer.GetStringAsync("/Admin/Orders?" + query + "&page=2");
        Assert.Equal(3, Regex.Matches(second, "data-order-id=").Count);
        var delivered = await reviewer.GetStringAsync("/Admin/Orders?" + query + "&status=Delivered");
        Assert.Contains($"data-order-id=\"{orders[0].Id}\"", delivered);
        Assert.Equal(2, Regex.Matches(delivered, "data-order-id=").Count);
        var pending = await reviewer.GetStringAsync("/Admin/Orders?" + query + "&status=Pending&pageSize=100");
        Assert.Equal(21, Regex.Matches(pending, "data-order-id=").Count);
        var none = await reviewer.GetStringAsync("/Admin/Orders?" + query + "&collection=Completed");
        Assert.Contains($"data-order-id=\"{orders[1].Id}\"", none);
        Assert.DoesNotContain($"data-order-id=\"{orders[0].Id}\"", none); // Delivered alone is not financial completion.
        foreach (var invalid in new[] { "status=999", "status=oops", "from=oops", "from=9999-01-01", "from=2026-02-02&through=2026-01-01", "collection=99", "promotion=99", "refund=99", "orderNumber=-1", "customer=" + new string('x', 101) })
            Assert.Equal(HttpStatusCode.BadRequest, (await reviewer.GetAsync("/Admin/Orders?" + invalid)).StatusCode);
        foreach (var path in new[] { "/Admin", "/Admin/Orders?status=Pending&page=999&pageSize=999", "/Admin/Reports?period=year", "/Admin/Reports/Products", "/Admin/Reports/Customers" })
        {
            Assert.Contains("AccessDenied", (await customer.GetAsync(path)).Headers.Location!.ToString());
            Assert.Contains("Login", (await anonymous.GetAsync(path)).Headers.Location!.ToString());
            Assert.Equal(HttpStatusCode.OK, (await reviewer.GetAsync(path)).StatusCode);
        }
        var dashboard = await reviewer.GetStringAsync("/Admin?period=custom&from=2068-04-27&through=2068-04-27");
        Assert.Contains("/Admin/Orders?status=Pending", dashboard);
        Assert.Contains("/Admin/Orders?status=FailedDelivery", dashboard);
        Assert.Contains("/Admin/Reports?period=custom", dashboard);
        Assert.DoesNotContain("/Admin/Audit", dashboard);
        Assert.DoesNotContain("/Admin/AdminUsers", dashboard);
        var report = await new CommerceReportService(db, TimeProvider.System).GetAsync(day, day);
        Assert.Contains($"data-metric=\"completed\">{report.CompletedOrders}</strong>", dashboard);
        Assert.Equal(90, report.NetSales);
        var reportPage = await reviewer.GetStringAsync("/Admin/Reports?period=custom&from=2068-04-27&through=2068-04-27");
        var dashboardMetrics = Regex.Matches(dashboard, "data-metric=\"[^\"]+\">([^<]+)").Select(x => x.Value).ToArray();
        var reportMetrics = Regex.Matches(reportPage, "data-metric=\"[^\"]+\">([^<]+)").Select(x => x.Value).ToArray();
        Assert.Equal(dashboardMetrics, reportMetrics);
        foreach (var path in new[] { "/Admin", "/Admin/Reports", "/Admin/Reports/Products" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await reviewer.GetAsync(path + "?period=custom&from=bad&through=2026-09-23")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await reviewer.GetAsync(path + "?period=custom&from=2026-09-23")).StatusCode);
        }
        foreach (var period in new[] { "day", "week", "month", "year" })
            Assert.Equal(HttpStatusCode.OK, (await reviewer.GetAsync("/Admin/Reports?period=" + period)).StatusCode);
        var details = await reviewer.GetStringAsync($"/Admin/Orders/Details/{orders[0].Id}");
        Assert.DoesNotContain("/Admin/Audit", details);
        Assert.Contains("__RequestVerificationToken", details);
        using var stranger = Client(factory); await LoginAsync(stranger, await UserAsync(factory));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/Orders/Details/{orders[0].Id}")).StatusCode);
    }
}

[Collection("SqlServer")]
public sealed class AdminOrderQueryTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Filters_UseCairoBoundariesStablePaginationAndRealLedgerFacts()
    {
        await using var db = fixture.CreateContext();
        var marker = "FILTER-" + Guid.NewGuid().ToString("N");
        var day = new DateOnly(2069, 4, 26);
        var start = CairoCalendar.StartOfDate(day); var end = CairoCalendar.StartOfDate(day.AddDays(1));
        Order New(DateTime time, OrderStatus status = OrderStatus.Pending) => new() { FullName = marker, Phone = "01234567890", CreatedAt = time, City = "Cairo", Area = "Test", Street = "Test", Building = "1", Status = status, Subtotal = 200, DeliveryFee = 15, Total = 215, PricingVersion = 1 };
        var before = New(start.AddSeconds(-1)); var first = New(start); var last = New(end.AddSeconds(-1)); var after = New(end);
        var delivered = New(start.AddHours(2), OrderStatus.Delivered);
        var completed = New(start.AddHours(3), OrderStatus.Delivered);
        completed.DeliveredAtUtc = completed.PaidAtUtc = completed.CompletedAtUtc = start.AddHours(4); completed.CollectedAmount = completed.Total;
        var identity = new StudentIdentity { Fingerprint = Guid.NewGuid().ToString("N"), VerifiedAtUtc = start };
        var student = New(start.AddHours(5)); student.StudentIdentity = identity;
        student.Promotion = new OrderPromotion { PromotionId = 1, StudentIdentity = identity, Kind = PromotionKind.Student, CustomerKey = marker, NameSnapshot = "Student", ValueSnapshot = 10, DiscountAmount = 20, State = RedemptionState.Reserved, ReservedAtUtc = start };
        var coupon = New(start.AddHours(6));
        coupon.Promotion = new OrderPromotion { Promotion = new Promotion { Kind = PromotionKind.Coupon, Code = marker, Name = "Coupon", Value = 10 }, Kind = PromotionKind.Coupon, CustomerKey = marker, NameSnapshot = "Coupon", DiscountAmount = 20, State = RedemptionState.Reserved, ReservedAtUtc = start };
        completed.Refunds.Add(new Refund { MerchandiseAmount = 10, Reason = "Test", RequestedBy = "Test", RequestedAtUtc = start, IdempotencyKey = Guid.NewGuid().ToString("N") });
        db.Orders.AddRange(before, first, last, after, delivered, completed, student, coupon); await db.SaveChangesAsync();
        var service = new AdminOrderQuery(db);
        AdminOrderFilter Filter() => new() { Customer = marker, From = day, Through = day };
        var all = await service.GetAsync(Filter());
        Assert.Equal(6, all.Orders.TotalCount); Assert.Equal(2, all.StatusCounts[OrderStatus.Delivered]);
        Assert.DoesNotContain(all.Orders.Items, x => x.Id == before.Id || x.Id == after.Id);
        foreach (var status in Enum.GetValues<OrderStatus>())
        {
            var f = Filter(); f.Status = status;
            var rows = await service.GetAsync(f);
            Assert.All(rows.Orders.Items, x => Assert.Equal(status, x.Status));
            Assert.Equal(6, rows.StatusCounts.Values.Sum());
        }
        var paged = Filter(); paged.PageSize = 2;
        var page1 = await service.GetAsync(paged); paged.Page = 2; var page2 = await service.GetAsync(paged);
        Assert.Equal(2, page1.Orders.Items.Count); Assert.Empty(page1.Orders.Items.Select(x => x.Id).Intersect(page2.Orders.Items.Select(x => x.Id)));
        paged.Page = int.MaxValue; paged.PageSize = int.MaxValue;
        var clamped = await service.GetAsync(paged); Assert.Equal(100, clamped.Orders.PageSize); Assert.Equal(1, clamped.Orders.PageNumber);
        var collected = Filter(); collected.Collection = CollectionFilter.Collected;
        Assert.Equal(completed.Id, Assert.Single((await service.GetAsync(collected)).Orders.Items).Id);
        collected.Collection = CollectionFilter.Completed;
        Assert.Equal(completed.Id, Assert.Single((await service.GetAsync(collected)).Orders.Items).Id);
        var promoted = Filter(); promoted.Promotion = OrderPromotionFilter.Student;
        Assert.Equal(student.Id, Assert.Single((await service.GetAsync(promoted)).Orders.Items).Id);
        promoted.Promotion = OrderPromotionFilter.Coupon;
        Assert.Equal(coupon.Id, Assert.Single((await service.GetAsync(promoted)).Orders.Items).Id);
        var refund = Filter(); refund.Refund = RefundState.Pending;
        Assert.Equal(completed.Id, Assert.Single((await service.GetAsync(refund)).Orders.Items).Id);
        var number = Filter(); number.OrderNumber = first.Id;
        Assert.Equal(first.Id, Assert.Single((await service.GetAsync(number)).Orders.Items).Id);
    }
}

public sealed class ReportPresetTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    [Theory]
    [InlineData("day", 2026, 9, 24)]
    [InlineData("week", 2026, 9, 21)]
    [InlineData("month", 2026, 9, 1)]
    [InlineData("year", 2026, 1, 1)]
    public void Presets_UseCairoTodayNotUtc(string period, int year, int month, int day)
    {
        var service = new CommerceReportService(null!, new Clock(new DateTimeOffset(2026, 9, 23, 22, 30, 0, TimeSpan.Zero)));
        var range = service.Range(period, null, null);
        Assert.Equal(new DateOnly(year, month, day), range.From);
        Assert.Equal(new DateOnly(2026, 9, 24), range.Through);
    }
    [Fact]
    public void CustomRange_ValidatesBoundariesAndLength()
    {
        var service = new CommerceReportService(null!, TimeProvider.System);
        Assert.Equal((new DateOnly(2026, 4, 24), new DateOnly(2026, 4, 25)), service.Range("custom", new(2026, 4, 24), new(2026, 4, 25)));
        Assert.Throws<CommerceRuleException>(() => service.Range("custom", null, null));
        Assert.Throws<CommerceRuleException>(() => service.Range("custom", new(2026, 2, 2), new(2026, 2, 1)));
        Assert.Throws<CommerceRuleException>(() => service.Range("custom", new(2025, 1, 1), new(2026, 1, 3)));
    }
}
