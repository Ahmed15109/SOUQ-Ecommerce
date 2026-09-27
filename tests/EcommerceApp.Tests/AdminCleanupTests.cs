using System.Net;
using System.Text.RegularExpressions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task MarkAllRead_EnforcesOwnershipRoleAntiforgeryAndRefreshesHeader()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var a = await UserAsync(factory); var b = await UserAsync(factory);
        var adminA = await UserAsync(factory, AppRoles.Admin); var adminB = await UserAsync(factory, AppRoles.SuperAdmin);
        using var customer = Client(factory); using var administrator = Client(factory); using var anonymous = Client(factory);
        await LoginAsync(customer, a); await LoginAsync(administrator, adminA);
        await using var db = fixture.CreateContext();
        var notifications = Enumerable.Range(0, 24).Select(i => new Notification { UserId = a.Id, Title = "إشعار", Message = "للاختبار" }).ToList();
        var other = new Notification { UserId = b.Id, Title = "خاص", Message = "لعميل آخر" };
        var shared = new Notification { IsForAdmin = true, Title = "للإدارة", Message = "مشترك" };
        db.Notifications.AddRange(notifications.Append(other).Append(shared)); await db.SaveChangesAsync();
        var page = await customer.GetStringAsync("/Notifications");
        Assert.Contains("data-notification-count=\"24\"", page);
        Assert.Contains("MarkAllAsRead", page);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsync("/Notifications/MarkAllAsRead", new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
        Assert.Contains("Login", (await anonymous.PostAsync("/Notifications/MarkAllAsRead", new FormUrlEncodedContent(new Dictionary<string,string>()))).Headers.Location!.ToString());
        Assert.Contains("AccessDenied", (await Post(customer, "/Admin/Notifications/MarkAllAsRead", page, new())).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await Post(customer, "/Notifications/MarkAllAsRead", page, new() { ["userId"] = b.Id, ["isAdmin"] = "true" })).StatusCode);
        Assert.Equal(0, await db.Notifications.CountAsync(x => x.UserId == a.Id && !x.IsRead));
        Assert.False((await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == other.Id)).IsRead);
        Assert.False((await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == shared.Id)).IsRead);
        page = await customer.GetStringAsync("/Notifications");
        Assert.Contains("data-notification-count=\"0\"", page);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(customer, "/Notifications/MarkAllAsRead", page, new())).StatusCode);
        page = await administrator.GetStringAsync("/Admin/Notifications");
        Assert.Equal(HttpStatusCode.BadRequest, (await administrator.PostAsync("/Admin/Notifications/MarkAllAsRead", new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
        Assert.Contains("Login", (await anonymous.PostAsync("/Admin/Notifications/MarkAllAsRead", new FormUrlEncodedContent(new Dictionary<string,string>()))).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await Post(administrator, "/Admin/Notifications/MarkAllAsRead", page, new() { ["userId"] = adminB.Id })).StatusCode);
        Assert.True(await db.NotificationReads.AnyAsync(x => x.NotificationId == shared.Id && x.UserId == adminA.Id));
        Assert.False(await db.NotificationReads.AnyAsync(x => x.NotificationId == shared.Id && x.UserId == adminB.Id));
        Assert.Contains("data-notification-count=\"0\"", await administrator.GetStringAsync("/Admin/Notifications"));
        // Repeated/concurrent real SQL requests must neither duplicate reads nor read another admin's inbox.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var context = fixture.CreateContext();
            await new NotificationService(context).MarkAllAsReadAsync(adminB.Id, true);
        }));
        Assert.Equal(1, await db.NotificationReads.CountAsync(x => x.NotificationId == shared.Id && x.UserId == adminB.Id));
        Assert.Equal(0, await new NotificationService(db).GetUnreadCountAsync(adminB.Id, true));
        Assert.Equal(1, await new NotificationService(db).GetUnreadCountAsync(b.Id, false));
        Assert.False((await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == shared.Id)).IsRead);
    }

    [Fact]
    public async Task CleanupPages_PreserveRoleBoundariesArabicAuditAndEncodedCouponTerms()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var admin = await UserAsync(factory, AppRoles.Admin); var super = await UserAsync(factory, AppRoles.SuperAdmin);
        using var reviewer = Client(factory); using var owner = Client(factory); using var anonymous = Client(factory);
        await LoginAsync(reviewer, admin); await LoginAsync(owner, super);
        await using var db = fixture.CreateContext();
        var code = "QA-" + Guid.NewGuid().ToString("N");
        var coupon = new Promotion { Code = code, Name = "<script>alert(1)</script>", Kind = PromotionKind.Coupon, DiscountKind = DiscountKind.Percentage,
            Value = 10, MinimumSubtotal = 100, MaximumDiscount = 50, GlobalLimit = 20, PerCustomerLimit = 2, Audience = PromotionAudience.VerifiedStudents,
            StartsAtUtc = DateTime.UtcNow.AddDays(-1), EndsAtUtc = DateTime.UtcNow.AddDays(1) };
        db.Promotions.Add(coupon);
        db.AuditEvents.AddRange(new AuditEvent { ActorId = super.Id, EntityType = "Order", EntityId = "987654", Action = "Order.Status", Details = "Pending -> Processing", AtUtc = DateTime.UtcNow },
            new AuditEvent { ActorId = "secret-actor-guid", EntityType = "StudentIdentity", EntityId = "private-identity", Action = "Student.IdentityTransferred", Details = "Fingerprint=secret-fingerprint;DocumentKey=private/file.png;PreviousAccount=private-guid;Reason=<script>alert(1)</script>", AtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var coupons = WebUtility.HtmlDecode(await reviewer.GetStringAsync("/Admin/Coupons"));
        Assert.Contains("data-coupon-id=\"" + coupon.Id + "\"", coupons);
        Assert.Contains("الحد الأقصى للخصم", coupons); Assert.Contains("الطلاب الموثقون", coupons); Assert.Contains("حد الاستخدام لكل حساب", coupons);
        Assert.DoesNotContain("<script>alert(1)</script>", await reviewer.GetStringAsync("/Admin/Coupons"));
        var audit = WebUtility.HtmlDecode(await owner.GetStringAsync("/Admin/Audit"));
        Assert.Contains("قيد الانتظار ← قيد المعالجة", audit);
        foreach (var sensitive in new[] { "secret-actor-guid", "private-identity", "secret-fingerprint", "private/file.png", "private-guid", "Order.Status", "Pending -> Processing" }) Assert.DoesNotContain(sensitive, audit);
        foreach (var path in new[] { "/Admin/Audit", "/Admin/AdminUsers" })
        {
            Assert.Contains("AccessDenied", (await reviewer.GetAsync(path)).Headers.Location!.ToString());
            Assert.Contains("Login", (await anonymous.GetAsync(path)).Headers.Location!.ToString());
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path)).StatusCode);
        }
        var dashboard = WebUtility.HtmlDecode(await owner.GetStringAsync("/Admin"));
        var footer = Regex.Match(dashboard, "<footer class=\"border-top footer[\\s\\S]*?</footer>").Value;
        Assert.NotEmpty(footer); Assert.DoesNotContain("/Admin", footer);
        Assert.DoesNotContain("استردادات بانتظار الصرف", dashboard);
        Assert.DoesNotContain("refund=Pending", dashboard);
        Assert.Equal(3, Regex.Matches(dashboard, "data-metric=").Count);
        Assert.DoesNotContain("<table", dashboard);
        foreach (var path in new[] { "/Admin", "/Admin/Orders", "/Admin/Reports", "/Admin/Reports/Customers", "/Admin/Coupons/Edit", "/Admin/Audit", "/Admin/Students" })
        {
            var html = WebUtility.HtmlDecode(await owner.GetStringAsync(path));
            Assert.DoesNotContain("بتوقيت القاهرة", html); Assert.DoesNotContain("التاريخ UTC", html);
        }
        var form = await reviewer.GetStringAsync("/Admin/Coupons/Edit");
        var invalid = await Post(reviewer, "/Admin/Coupons/Edit", form, new() { ["Code"] = "", ["Name"] = "", ["Value"] = "bad" });
        var errors = WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync());
        Assert.Contains("هذا الحقل مطلوب", errors); Assert.Contains("القيمة المدخلة غير صحيحة", errors);
        Assert.DoesNotContain("field is required", errors); Assert.DoesNotContain("The value", errors);
    }

    [Fact]
    public async Task Coupons_AggregatesReservationsWithoutLoadingUsageAndPaginates()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var client = Client(factory); await LoginAsync(client, await UserAsync(factory, AppRoles.Admin));
        await using var db = fixture.CreateContext();
        var marker = Guid.NewGuid().ToString("N");
        var coupons = Enumerable.Range(0, 21).Select(i => new Promotion { Kind = PromotionKind.Coupon, Code = marker + i, Name = "عرض للاختبار", Value = 10 }).ToArray();
        db.Promotions.AddRange(coupons); await db.SaveChangesAsync();
        var coupon = coupons[^1];
        foreach (var state in Enum.GetValues<RedemptionState>())
            db.Orders.Add(new Order { FullName = "عميل", Phone = "01000000000", City = "القاهرة", Area = "اختبار", Street = "اختبار", Building = "1", Subtotal = 100, DeliveryFee = 15, Total = 105, DiscountTotal = 10,
                Promotion = new OrderPromotion { PromotionId = coupon.Id, Kind = PromotionKind.Coupon, DiscountAmount = 10, NameSnapshot = "عرض", CustomerKey = marker + state, State = state } });
        await db.SaveChangesAsync();
        var first = WebUtility.HtmlDecode(await client.GetStringAsync("/Admin/Coupons"));
        Assert.Equal(20, Regex.Matches(first, "data-coupon-id=").Count);
        Assert.Contains("1 مستهلك · 1 محجوز", first);
        Assert.DoesNotContain($"data-coupon-id=\"{coupons[0].Id}\"", first);
        Assert.Contains($"data-coupon-id=\"{coupons[0].Id}\"", await client.GetStringAsync("/Admin/Coupons?page=2"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Admin/Coupons?page=2147483647")).StatusCode);
    }
}

public sealed class ArabicAuditDisplayTests
{
    [Theory]
    [InlineData("Order.Status", "Pending -> Processing", "قيد الانتظار ← قيد المعالجة")]
    [InlineData("Student.Approved", "secret", "تم اعتماد طلب تحقق الطالب")]
    [InlineData("Student.EligibilityChanged", "VerifiedBefore=True;VerifiedAfter=False;Reason=secret", "الأهلية: مفعّل ← معطل")]
    [InlineData("Refund.Requested", "Order=42; secret", "طلب استرداد للطلب #42")]
    public void KnownEvents_TranslateOnlySafeFields(string action, string details, string expected) =>
        Assert.Equal(expected, AuditDisplay.Description(new AuditEvent { Action = action, Details = details }));

    [Fact]
    public void UnknownOrHostileValues_DoNotLeakRawDetails()
    {
        var item = new AuditEvent { Action = "internal.secret", EntityType = "private", EntityId = "secret", Details = "<script>secret</script>" };
        Assert.DoesNotContain("secret", AuditDisplay.Description(item)); Assert.Equal("سجل", AuditDisplay.Reference(item));
        Assert.Equal("غير معروف", AuditDisplay.Value("<script>"));
        Assert.Equal("مقبول", ArabicDisplay.Verification(VerificationState.Approved));
        var now = DateTime.UtcNow;
        Assert.Equal("مجدول", ArabicDisplay.CouponStatus(new Promotion { StartsAtUtc = now.AddMinutes(1) }, 0, now));
        Assert.Equal("منتهي", ArabicDisplay.CouponStatus(new Promotion { EndsAtUtc = now }, 0, now));
        Assert.Equal("مستنفد", ArabicDisplay.CouponStatus(new Promotion { GlobalLimit = 2 }, 2, now));
        Assert.Equal("معطل", ArabicDisplay.CouponStatus(new Promotion { Enabled = false }, 0, now));
    }
}
