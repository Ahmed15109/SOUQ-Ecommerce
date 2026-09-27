using System.Net;
using System.Net.Http.Json;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task OrderOperator_OnlyGetsOrderWorkspaceAndPermittedLifecycleActions()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var staff = await UserAsync(factory, AppRoles.OrderOperations); var buyer = await UserAsync(factory);
        using var employee = Client(factory); using var customer = Client(factory);
        await LoginAsync(employee, staff); await LoginAsync(customer, buyer);
        await using var db = fixture.CreateContext();
        var order = new Order { UserId = buyer.Id, FullName = "عميل المتابعة", Phone = "01000000000", City = "القاهرة", Area = "اختبار", Street = "اختبار", Building = "1", Subtotal = 100, DeliveryFee = 15, Total = 115, PricingVersion = 1 };
        db.Orders.Add(order); await db.SaveChangesAsync();
        var dashboard = WebUtility.HtmlDecode(await employee.GetStringAsync("/Admin"));
        Assert.Contains("مسؤول الطلبات", dashboard); Assert.Contains("طلبات جديدة", dashboard);
        Assert.Contains("/Admin/Orders?status=Pending", dashboard);
        Assert.Contains("data-staff-unread", dashboard); Assert.Contains("order-notifications.js", dashboard);
        foreach (var path in new[] { "/Admin/Reports", "/Admin/Coupons", "/Admin/Students", "/Admin/Products", "/Admin/Categories", "/Admin/AdminUsers", "/Admin/Audit", "/Admin/PharmacyRequests" })
        {
            Assert.DoesNotContain(path, dashboard);
            Assert.Contains("AccessDenied", (await employee.GetAsync(path)).Headers.Location!.ToString());
        }
        foreach (var path in new[] { "/Admin", "/Admin/Orders", $"/Admin/Orders/Details/{order.Id}", "/Admin/Notifications", "/Admin/Notifications/Summary" })
            Assert.Contains("AccessDenied", (await customer.GetAsync(path)).Headers.Location!.ToString());
        var page = await employee.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
        foreach (var path in new[] { "/Admin/Orders/ConfirmCollection", "/Admin/Refunds/Request", "/Admin/Refunds/Decide", "/Admin/AdminUsers/Create", "/Admin/Students/Decide", "/Admin/Coupons/Edit" })
            Assert.Contains("AccessDenied", (await Post(employee, path, page, new() { ["id"] = order.Id.ToString() })).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await employee.PostAsync("/Admin/Orders/UpdateStatus", new FormUrlEncodedContent([]))).StatusCode);
        // Can't skip processing/shipping, and no financial completion is inferred from delivery.
        await Post(employee, "/Admin/Orders/UpdateStatus", page, new() { ["id"] = order.Id.ToString(), ["status"] = "3", ["rowVersion"] = Input(page, "rowVersion") });
        Assert.Equal(OrderStatus.Pending, (await db.Orders.AsNoTracking().SingleAsync(x => x.Id == order.Id)).Status);
        foreach (var status in new[] { 1, 2, 3 })
        {
            page = await employee.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(employee, "/Admin/Orders/UpdateStatus", page, new() { ["id"] = order.Id.ToString(), ["status"] = status.ToString(), ["rowVersion"] = Input(page, "rowVersion") })).StatusCode);
        }
        var delivered = await db.Orders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
        Assert.NotNull(delivered.DeliveredAtUtc); Assert.Null(delivered.PaidAtUtc); Assert.Null(delivered.CompletedAtUtc);
        page = await employee.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
        Assert.DoesNotContain("action=\"/Admin/Orders/ConfirmCollection", page);
        Assert.DoesNotContain("/Admin/Refunds", page); Assert.DoesNotContain("/Admin/Reports", page);
    }

    [Fact]
    public async Task Checkout_InboxIsAtomicIdempotentAuthorizedAndIndividuallyReadable()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var buyer = await UserAsync(factory); var staffA = await UserAsync(factory, AppRoles.OrderOperations); var staffB = await UserAsync(factory, AppRoles.OrderOperations);
        using var customer = Client(factory); using var employee = Client(factory);
        await LoginAsync(customer, buyer); await LoginAsync(employee, staffA);
        await using var db = fixture.CreateContext();
        var product = new Product { Name = "منتج اختبار معزول", CategoryId = 1, Price = 100 };
        var hidden = new Notification { IsForAdmin = true, Title = "إشعار إداري خاص", Message = "لا يخص الطلبات" };
        var privateNotice = new Notification { UserId = buyer.Id, Title = "خاص بالعميل", Message = "خاص" };
        db.AddRange(product, hidden, privateNotice); await db.SaveChangesAsync();
        var page = await customer.GetStringAsync("/Orders");
        await Post(customer, "/Cart/AddToCart", page, new() { ["id"] = product.Id.ToString() });
        page = await customer.GetStringAsync("/Checkout");
        var input = new Dictionary<string,string>
        {
            ["Name"] = "عميل اختبار", ["Phone"] = "01000000000", ["City"] = "القاهرة", ["Area"] = "اختبار", ["Street"] = "اختبار", ["Building"] = "1",
            ["IdempotencyKey"] = Input(page,"IdempotencyKey"), ["ReviewedTotal"] = Input(page,"ReviewedTotal"), ["ReviewedPromotionId"] = Input(page,"ReviewedPromotionId")
        };
        Assert.Equal(HttpStatusCode.Redirect, (await Post(customer, "/Checkout/Submit", page, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(customer, "/Checkout/Submit", page, input)).StatusCode);
        var order = await db.Orders.AsNoTracking().SingleAsync(x => x.UserId == buyer.Id);
        var notice = await db.Notifications.AsNoTracking().SingleAsync(x => x.OrderId == order.Id && x.IsForAdmin);
        Assert.Equal($"طلب جديد #{order.Id}", notice.Title); Assert.Contains("عميل اختبار", notice.Message); Assert.Contains("115", notice.Message);
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.OrderId == order.Id));
        var inbox = await employee.GetStringAsync("/Admin/Notifications");
        Assert.Contains($"/Admin/Notifications/Open/{notice.Id}", inbox);
        Assert.DoesNotContain("إشعار إداري خاص", WebUtility.HtmlDecode(inbox));
        Assert.DoesNotContain("خاص بالعميل", WebUtility.HtmlDecode(inbox));
        var counts = await employee.GetFromJsonAsync<Dictionary<string,int>>("/Admin/Notifications/Summary");
        Assert.Equal(await db.Orders.CountAsync(x => x.Status == OrderStatus.Pending), counts!["pending"]);
        Assert.True(counts["unread"] > 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await employee.PostAsync($"/Admin/Notifications/Open/{notice.Id}", new FormUrlEncodedContent([]))).StatusCode);
        foreach (var id in new[] { hidden.Id, privateNotice.Id, int.MaxValue })
            Assert.Equal(HttpStatusCode.NotFound, (await Post(employee, $"/Admin/Notifications/Open/{id}", inbox, new())).StatusCode);
        var opened = await Post(employee, $"/Admin/Notifications/Open/{notice.Id}", inbox, new() { ["orderId"] = int.MaxValue.ToString(), ["userId"] = staffB.Id });
        Assert.Equal($"/Admin/Orders/Details/{order.Id}", opened.Headers.Location!.OriginalString);
        Assert.True(await db.NotificationReads.AnyAsync(x => x.NotificationId == notice.Id && x.UserId == staffA.Id));
        Assert.False(await db.NotificationReads.AnyAsync(x => x.NotificationId == notice.Id && x.UserId == staffB.Id));
        await Post(employee, "/Admin/Notifications/MarkAllAsRead", inbox, new());
        Assert.False(await db.NotificationReads.AnyAsync(x => x.NotificationId == hidden.Id && x.UserId == staffA.Id));
        Assert.Equal(0, (await employee.GetFromJsonAsync<Dictionary<string,int>>("/Admin/Notifications/Summary"))!["unread"]);
        var service = new NotificationService(db);
        Assert.Null(await service.FindAccessibleAsync(notice.Id, buyer.Id, true));
        Assert.Null(await service.FindAccessibleAsync(privateNotice.Id, staffA.Id, false));
        Assert.Equal(0, await service.GetUnreadCountAsync(buyer.Id, true));
        Assert.True(await service.GetUnreadCountAsync(staffB.Id, true) > 0);
        await Post(employee, $"/Admin/Notifications/MarkAsRead/{privateNotice.Id}", inbox, new());
        Assert.False((await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == privateNotice.Id)).IsRead);
    }

    [Fact]
    public async Task FailedCheckoutAndRolledBackTransaction_LeaveNoNotification()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var user = await UserAsync(factory);
        using var scope = factory.Services.CreateScope();
        var input = new EcommerceApp.ViewModels.CheckoutViewModel { Name = "اختبار", Phone = "01000000000", City = "القاهرة", Area = "اختبار", Street = "اختبار", Building = "1", IdempotencyKey = Guid.NewGuid().ToString("N") };
        await Assert.ThrowsAsync<CommerceRuleException>(() => scope.ServiceProvider.GetRequiredService<CheckoutService>().PlaceAsync(user.Id, input));
        var runner = new CommerceTransactionRunner(fixture.Factory);
        int orderId = 0;
        await Assert.ThrowsAsync<CommerceRuleException>(() => runner.ExecuteAsync<int>(async db =>
        {
            var order = new Order { UserId = user.Id, FullName = "اختبار", Phone = "01000000000", City = "القاهرة", Area = "اختبار", Street = "اختبار", Building = "1", Subtotal = 100, DeliveryFee = 15, Total = 115 };
            db.Orders.Add(order); await db.SaveChangesAsync(); orderId = order.Id;
            new NotificationService(db).AddOrderNotifications(order, user.Id);
            await db.SaveChangesAsync();
            throw new CommerceRuleException("فشل اختباري بعد حفظ الإشعار وقبل الالتزام");
        }));
        await using var read = fixture.CreateContext();
        Assert.False(await read.Orders.AnyAsync(x => x.UserId == user.Id));
        Assert.False(await read.Notifications.AnyAsync(x => x.OrderId == orderId || x.UserId == user.Id));
    }

    [Fact]
    public async Task Provisioning_RejectsPrivilegeEscalationAndMapsPasswordValidation()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var owner = await UserAsync(factory, AppRoles.SuperAdmin);
        await UserAsync(factory, AppRoles.OrderOperations);
        using var client = Client(factory); await LoginAsync(client, owner);
        var page = await client.GetStringAsync("/Admin/AdminUsers/Create");
        var email = Guid.NewGuid().ToString("N") + "@example.test";
        var values = new Dictionary<string,string> { ["FullName"] = "مسؤول الطلبات", ["Email"] = email, ["Password"] = "lowercase123", ["ConfirmPassword"] = "lowercase123", ["Role"] = AppRoles.OrderOperations };
        var weak = await Post(client, "/Admin/AdminUsers/Create", page, values);
        Assert.Equal(HttpStatusCode.OK, weak.StatusCode);
        Assert.Contains("حرف لاتيني كبير", WebUtility.HtmlDecode(await weak.Content.ReadAsStringAsync()));
        values["Password"] = values["ConfirmPassword"] = "Testing-password123";
        values["Role"] = AppRoles.SuperAdmin;
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/Admin/AdminUsers/Create", page, values)).StatusCode);
        await using var db = fixture.CreateContext();
        Assert.False(await db.Users.AnyAsync(x => x.Email == email));
        values["Role"] = AppRoles.OrderOperations;
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, "/Admin/AdminUsers/Create", page, values)).StatusCode);
        var user = await db.Users.SingleAsync(x => x.Email == email);
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == user.Id select r.Name).ToListAsync();
        Assert.Equal(new[] { AppRoles.OrderOperations }, roles);
        Assert.Contains("مسؤول الطلبات", WebUtility.HtmlDecode(await client.GetStringAsync("/Admin/AdminUsers")));
    }
}
