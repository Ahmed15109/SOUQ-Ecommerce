using System.Net;
using System.Text.RegularExpressions;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed partial class CommerceHttpTests(SqlServerFixture fixture)
{
    private sealed class Factory(string connection, TimeProvider? clock = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            if (clock != null) builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
            builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
            builder.UseSetting("Database:SeedIdentityOnStartup", "false");
            builder.UseSetting("Students:FingerprintKey", Convert.ToBase64String(Enumerable.Range(1,32).Select(x => (byte)x).ToArray()));
            builder.UseSetting("Uploads:RequireMalwareScan", "false"); // Test images only; scanner behavior has its own tests.
        }
    }

    private static HttpClient Client(Factory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    private static string Token(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Rendered form must contain an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
    private static async Task<ApplicationUser> UserAsync(Factory factory, string? role = null)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var id = Guid.NewGuid().ToString("N");
        var user = new ApplicationUser { UserName = id + "@example.test", Email = id + "@example.test", EmailConfirmed = true, FullName = "HTTP customer", PhoneNumber = "01000000000", CreatedAtUtc = DateTime.UtcNow };
        Assert.True((await users.CreateAsync(user, "Testing-password123")).Succeeded);
        if (role != null)
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            if (!await roles.RoleExistsAsync(role)) Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        return user;
    }
    private static async Task LoginAsync(HttpClient client, ApplicationUser user)
    {
        var page = await client.GetStringAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["Email"] = user.Email!, ["Password"] = "Testing-password123", ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotEqual("/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task RealIdentityCookies_EnforceRoleOwnerAndAntiforgery_AndRenderAdminPages()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var owner = await UserAsync(factory); var other = await UserAsync(factory); var admin = await UserAsync(factory, AppRoles.Admin);
        int orderId;
        await using (var db = fixture.CreateContext())
        {
            var order = new Order { UserId = owner.Id, FullName = "<script>alert('x')</script>", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1", Subtotal = 200, DeliveryFee = 15, Total = 215 };
            db.Orders.Add(order); await db.SaveChangesAsync(); orderId = order.Id;
        }
        using var anonymous = Client(factory); using var customer = Client(factory); using var stranger = Client(factory); using var reviewer = Client(factory);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync("/Students")).StatusCode);
        await LoginAsync(customer, owner); await LoginAsync(stranger, other); await LoginAsync(reviewer, admin);
        Assert.Equal(HttpStatusCode.Redirect, (await customer.GetAsync("/Admin/Coupons")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/Orders/Details/{orderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/Checkout/InvoicePdf/{orderId}")).StatusCode);
        var detail = await customer.GetStringAsync($"/Orders/Details/{orderId}");
        Assert.DoesNotContain("<script>alert('x')</script>", detail);
        Assert.Equal(HttpStatusCode.BadRequest, (await reviewer.PostAsync("/Admin/Orders/ConfirmCollection", new FormUrlEncodedContent(new Dictionary<string,string> { ["id"] = orderId.ToString() }))).StatusCode);
        foreach (var path in new[] { "/Students", "/Admin/Students", "/Admin/Coupons", "/Admin/Coupons/Edit", "/Admin/Reports", "/Admin/Reports/Customers", "/Admin/Reports/Products", $"/Admin/Orders/Details/{orderId}" })
        {
            var response = await reviewer.GetAsync(path);
            Assert.True(response.StatusCode == HttpStatusCode.OK, path + " returned " + response.StatusCode);
        }
    }

    [Fact]
    public async Task CustomerStudentCouponRefundJourney_UsesActualFormsAndIdentityCookies()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var student = await UserAsync(factory); var admin = await UserAsync(factory, AppRoles.SuperAdmin); var stranger = await UserAsync(factory);
        using var buyer = Client(factory); using var operatorClient = Client(factory); using var other = Client(factory);
        await LoginAsync(buyer, student); await LoginAsync(operatorClient, admin); await LoginAsync(other, stranger);
        var page = await buyer.GetStringAsync("/Students");
        using var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent(Token(page)), "__RequestVerificationToken");
        multipart.Add(new StringContent("00" + Guid.NewGuid().ToString("N")), "StudentNumber");
        multipart.Add(new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7XcAAAAASUVORK5CYII=")), "Document", "test-card.png");
        Assert.Equal(HttpStatusCode.Redirect, (await buyer.PostAsync("/Students/Submit", multipart)).StatusCode);
        await using var db = fixture.CreateContext();
        var application = await db.StudentApplications.AsNoTracking().SingleAsync(x => x.UserId == student.Id);
        try
        {
            var privateDocument = await buyer.GetAsync($"/Students/Document/{application.Id}");
            Assert.Equal(HttpStatusCode.OK, privateDocument.StatusCode);
            Assert.True(privateDocument.Headers.CacheControl?.NoStore);
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Students/Document/{application.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync("/uploads/students/" + application.DocumentKey)).StatusCode);
            page = await operatorClient.GetStringAsync($"/Admin/Students/Details/{application.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Students/Decide", page, new()
            { ["id"] = application.Id.ToString(), ["approve"] = "true", ["reason"] = "Card reviewed", ["rowVersion"] = Convert.ToBase64String(application.RowVersion) })).StatusCode);
            var product = new Product { Name = "Journey product", CategoryId = 1, Price = 200 };
            db.Products.Add(product); await db.SaveChangesAsync();
            page = await buyer.GetStringAsync("/Students");
            Assert.Contains("10", page);
            Assert.Equal(HttpStatusCode.OK, (await Post(buyer, "/Cart/AddToCart", page, new() { ["id"] = product.Id.ToString() })).StatusCode);
            page = await buyer.GetStringAsync("/Checkout");
            var notesField = Regex.Match(page, "<textarea[^>]*id=\"Notes\"[^>]*>").Value;
            Assert.NotEmpty(notesField);
            Assert.DoesNotContain("data-val-required", notesField);
            Assert.Contains("data-valmsg-for=\"Notes\"", page);
            var checkout = new Dictionary<string,string>
            {
                ["Name"] = "Journey customer", ["Phone"] = "01000000000", ["City"] = "Cairo", ["Area"] = "Test", ["Street"] = "Test", ["Building"] = "1",
                ["Notes"] = "", // Browsers submit an empty value for the optional textarea.
                ["IdempotencyKey"] = Input(page,"IdempotencyKey"), ["ReviewedTotal"] = Input(page,"ReviewedTotal"), ["ReviewedPromotionId"] = Input(page,"ReviewedPromotionId"),
                ["DeliveryFee"] = "0", ["DiscountTotal"] = "99999" // hostile browser values are never authoritative
            };
            var submitted = await Post(buyer, "/Checkout/Submit", page, checkout);
            Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);
            var order = await db.Orders.AsNoTracking().Include(x => x.OrderItems).SingleAsync(x => x.UserId == student.Id);
            Assert.Equal(195, order.Total); Assert.Equal(15, order.DeliveryFee); Assert.Equal(20, order.DiscountTotal);
            Assert.Equal(HttpStatusCode.OK, (await buyer.GetAsync($"/Checkout/InvoicePdf/{order.Id}")).StatusCode);
            foreach (var status in new[] { 1, 2, 3 })
            {
                page = await operatorClient.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
                Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Orders/UpdateStatus", page, new()
                { ["id"] = order.Id.ToString(), ["status"] = status.ToString(), ["rowVersion"] = Input(page,"rowVersion") })).StatusCode);
            }
            page = await operatorClient.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Orders/ConfirmCollection", page, new()
            { ["id"] = order.Id.ToString(), ["rowVersion"] = Input(page,"rowVersion") })).StatusCode);
            page = await operatorClient.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Refunds/Request", page, new()
            { ["OrderId"] = order.Id.ToString(), ["IdempotencyKey"] = Guid.NewGuid().ToString("N"), ["Reason"] = "Full merchandise", ["DeliveryAmount"] = "0", ["Items[0].OrderItemId"] = order.OrderItems[0].Id.ToString(), ["Items[0].Amount"] = "180" })).StatusCode);
            var refund = await db.Refunds.AsNoTracking().SingleAsync(x => x.OrderId == order.Id);
            page = await operatorClient.GetStringAsync($"/Admin/Orders/Details/{order.Id}");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Refunds/Decide", page, new()
            { ["orderId"] = order.Id.ToString(), ["refundId"] = refund.Id.ToString(), ["complete"] = "true", ["reference"] = "journey-" + Guid.NewGuid().ToString("N"), ["rowVersion"] = Convert.ToBase64String(refund.RowVersion) })).StatusCode);
            Assert.Equal(RedemptionState.Released, (await db.OrderPromotions.AsNoTracking().SingleAsync(x => x.OrderId == order.Id)).State);
            var code = "HTTP-" + Guid.NewGuid().ToString("N");
            page = await operatorClient.GetStringAsync("/Admin/Coupons/Edit");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(operatorClient, "/Admin/Coupons/Edit", page, new()
            { ["Code"] = code, ["Name"] = "Journey coupon", ["DiscountKind"] = "1", ["Value"] = "25", ["MinimumSubtotal"] = "0", ["Enabled"] = "true", ["GlobalLimit"] = "2", ["PerCustomerLimit"] = "1", ["Audience"] = "0" })).StatusCode);
            page = await buyer.GetStringAsync("/Students");
            await Post(buyer, "/Cart/AddToCart", page, new() { ["id"] = product.Id.ToString() });
            page = await buyer.GetStringAsync("/Checkout");
            checkout["IdempotencyKey"] = Input(page, "IdempotencyKey"); checkout["ReviewedTotal"] = Input(page, "ReviewedTotal"); checkout["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId"); checkout["CouponCode"] = code;
            var typedOnly = await Post(buyer, "/Checkout/Submit", page, checkout);
            Assert.Equal(HttpStatusCode.OK, typedOnly.StatusCode);
            page = await typedOnly.Content.ReadAsStringAsync();
            var typedOnlyHtml = WebUtility.HtmlDecode(page);
            Assert.Contains("Apply Code", typedOnlyHtml);
            Assert.DoesNotContain("تغير الخصم أو الإجمالي", typedOnlyHtml);
            Assert.Equal(1, await db.Orders.CountAsync(x => x.UserId == student.Id));
            checkout["ReviewedTotal"] = Input(page, "ReviewedTotal");
            checkout["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId");
            var review = await Post(buyer, "/Checkout/ApplyCoupon", page, checkout);
            Assert.Equal(HttpStatusCode.OK, review.StatusCode);
            page = await review.Content.ReadAsStringAsync();
            Assert.Contains("تم تطبيق الكوبون بنجاح", WebUtility.HtmlDecode(page));
            checkout["ReviewedTotal"] = Input(page, "ReviewedTotal"); checkout["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId");
            checkout["AppliedCouponCode"] = Input(page, "AppliedCouponCode");
            Assert.Equal(HttpStatusCode.Redirect, (await Post(buyer, "/Checkout/Submit", page, checkout)).StatusCode);
            var couponOrder = await db.Orders.AsNoTracking().Include(x => x.Promotion).SingleAsync(x => x.UserId == student.Id && x.Id != order.Id);
            Assert.Equal(190, couponOrder.Total); Assert.Equal(PromotionKind.Coupon, couponOrder.Promotion!.Kind);
            Assert.Equal(HttpStatusCode.OK, (await operatorClient.GetAsync($"/Admin/Coupons/Usage/{couponOrder.Promotion.PromotionId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await operatorClient.GetAsync("/Admin/Reports")).StatusCode);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<EcommerceApp.Services.IStudentDocumentStore>().Delete(application.DocumentKey);
        }
    }

    [Fact]
    public async Task Checkout_IneligibleCoupon_RendersItsMinimumWithoutARequestFailure()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var customer = await UserAsync(factory);
        var code = "MIN-" + Guid.NewGuid().ToString("N");
        await using (var db = fixture.CreateContext())
        {
            var product = new Product { Name = "Minimum coupon product", Price = 50, CategoryId = 1 };
            var cart = new Cart { UserId = customer.Id };
            db.AddRange(product, cart, new Promotion
            {
                Kind = PromotionKind.Coupon,
                Code = code,
                Name = "Minimum coupon",
                DiscountKind = DiscountKind.Percentage,
                Value = 10,
                MinimumSubtotal = 200,
                Enabled = true,
                Audience = PromotionAudience.Everyone,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            db.DbCartItems.Add(new DbCartItem
            {
                CartId = cart.Id,
                ProductId = product.Id,
                Quantity = 1,
                UnitPriceSnapshot = 50,
                ProductNameSnapshot = product.Name
            });
            await db.SaveChangesAsync();
        }

        using var client = Client(factory);
        await LoginAsync(client, customer);
        var page = await client.GetStringAsync("/Checkout");
        var initialReviewedTotal = Input(page, "ReviewedTotal");
        var response = await Post(client, "/Checkout/ApplyCoupon", page, new()
        {
            ["Name"] = "Coupon customer",
            ["Phone"] = "01000000000",
            ["City"] = "Cairo",
            ["Area"] = "Test",
            ["Street"] = "Test",
            ["Building"] = "1",
            ["IdempotencyKey"] = Input(page, "IdempotencyKey"),
            ["ReviewedTotal"] = Input(page, "ReviewedTotal"),
            ["ReviewedPromotionId"] = Input(page, "ReviewedPromotionId"),
            ["CouponCode"] = code
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("الحد الأدنى لاستخدام الكوبون", html);
        Assert.Contains("200", html);
        Assert.DoesNotContain("تغير الخصم أو الإجمالي", html);
        Assert.Equal(initialReviewedTotal, Input(html, "ReviewedTotal"));
        await using var read = fixture.CreateContext();
        Assert.False(await read.Orders.AnyAsync(x => x.UserId == customer.Id));
    }

    private static string Input(string html, string name)
    {
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        Assert.True(match.Success, "Missing input " + name);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static int[] OfferedStatuses(string html)
    {
        var select = Regex.Match(html, "<select[^>]*name=\"status\"[^>]*>(.*?)</select>", RegexOptions.Singleline);
        return select.Success
            ? Regex.Matches(select.Groups[1].Value, "<option[^>]*value=\"([0-9]+)\"")
                .Select(match => int.Parse(match.Groups[1].Value)).ToArray()
            : [];
    }

    private static string OrderNotificationLink(string html, int orderId, bool admin)
    {
        var prefix = admin ? "/Admin/Orders/Details/" : "/Orders/Details/";
        var links = Regex.Matches(html, "href=\"([^\"]+)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value));
        var link = links.FirstOrDefault(link => link.EndsWith(prefix + orderId, StringComparison.Ordinal));
        Assert.NotNull(link);
        return link;
    }

    private static async Task<string> OpenAdminOrderNotification(HttpClient client, int orderId)
    {
        var inbox = await client.GetStringAsync("/Admin/Notifications");
        var form = Regex.Matches(inbox, "<form\\b[^>]*>.*?</form>", RegexOptions.Singleline)
            .Select(m => m.Value).Single(f => f.Contains($"aria-label=\"فتح الطلب {orderId}\""));
        var action = WebUtility.HtmlDecode(Regex.Match(form, "action=\"([^\"]+)\"").Groups[1].Value);
        var response = await Post(client, action, form, new());
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/Admin/Orders/Details/{orderId}", response.Headers.Location!.OriginalString);
        return response.Headers.Location.OriginalString;
    }

    [Fact]
    public async Task OrderNotification_CancellationFollowsCurrentState_AndStalePostShowsFriendlyError()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var buyer = await UserAsync(factory); var admin = await UserAsync(factory, AppRoles.Admin);
        using var customer = Client(factory); using var reviewer = Client(factory);
        await LoginAsync(customer, buyer); await LoginAsync(reviewer, admin);
        int productId;
        await using (var db = fixture.CreateContext())
        {
            var product = new Product { Name = "Notification cancellation journey", Price = 200, CategoryId = 1 };
            db.Products.Add(product); await db.SaveChangesAsync(); productId = product.Id;
        }

        async Task<int> CheckoutAsync()
        {
            var cart = await customer.GetStringAsync("/Cart");
            Assert.Equal(HttpStatusCode.OK, (await Post(customer, "/Cart/AddToCart", cart,
                new() { ["id"] = productId.ToString() })).StatusCode);
            var checkout = await customer.GetStringAsync("/Checkout");
            var response = await Post(customer, "/Checkout/Submit", checkout, new()
            {
                ["Name"] = "Notification customer", ["Phone"] = "01000000000", ["City"] = "Cairo",
                ["Area"] = "Test", ["Street"] = "Test", ["Building"] = "1",
                ["IdempotencyKey"] = Input(checkout, "IdempotencyKey"),
                ["ReviewedTotal"] = Input(checkout, "ReviewedTotal"),
                ["ReviewedPromotionId"] = Input(checkout, "ReviewedPromotionId")
            });
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            await using var db = fixture.CreateContext();
            return await db.Orders.Where(order => order.UserId == buyer.Id)
                .OrderByDescending(order => order.Id).Select(order => order.Id).FirstAsync();
        }

        async Task<Order> CurrentAsync(int id)
        {
            await using var db = fixture.CreateContext();
            return await db.Orders.AsNoTracking().SingleAsync(order => order.Id == id);
        }

        async Task<HttpResponseMessage> ChangeAsync(int id, OrderStatus status, string page) =>
            await Post(reviewer, "/Admin/Orders/UpdateStatus", page, new()
            {
                ["id"] = id.ToString(), ["status"] = ((int)status).ToString(),
                ["rowVersion"] = Input(page, "rowVersion")
            });

        async Task<HttpResponseMessage> CancelAsCustomerAsync(int id, string page) =>
            await Post(customer, "/Orders/Cancel", page, new()
            {
                ["id"] = id.ToString(), ["rowVersion"] = Input(page, "rowVersion")
            });

        var first = await CheckoutAsync();
        Assert.Equal(OrderStatus.Pending, (await CurrentAsync(first)).Status);
        var firstLink = await OpenAdminOrderNotification(reviewer, first);
        var pendingPage = await reviewer.GetStringAsync(firstLink);
        Assert.Equal([1, 4], OfferedStatuses(pendingPage));
        var customerLink = OrderNotificationLink(await customer.GetStringAsync("/Notifications"), first, admin: false);
        var customerPendingPage = await customer.GetStringAsync(customerLink);
        Assert.Contains("/Orders/Cancel", customerPendingPage);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsync("/Orders/Cancel",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = first.ToString() }))).StatusCode);
        var outsider = await UserAsync(factory);
        using (var other = Client(factory))
        {
            await LoginAsync(other, outsider);
            var otherPage = await other.GetStringAsync("/Cart");
            Assert.Equal(HttpStatusCode.NotFound, (await Post(other, "/Orders/Cancel", otherPage, new()
            {
                ["id"] = first.ToString(), ["rowVersion"] = Input(customerPendingPage, "rowVersion")
            })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Redirect, (await CancelAsCustomerAsync(first, customerPendingPage)).StatusCode);
        Assert.Equal(OrderStatus.Canceled, (await CurrentAsync(first)).Status);
        Assert.Empty(OfferedStatuses(await reviewer.GetStringAsync(firstLink)));
        Assert.DoesNotContain("/Orders/Cancel", await customer.GetStringAsync(customerLink));
        var canceledRetry = await CancelAsCustomerAsync(first, customerPendingPage);
        Assert.Equal(HttpStatusCode.Redirect, canceledRetry.StatusCode);
        Assert.Contains("alert-danger", await customer.GetStringAsync(canceledRetry.Headers.Location!.ToString()));
        Assert.Equal(OrderStatus.Canceled, (await CurrentAsync(first)).Status);

        var second = await CheckoutAsync();
        var staleLink = await OpenAdminOrderNotification(reviewer, second);
        var stalePendingPage = await reviewer.GetStringAsync(staleLink);
        var customerStaleLink = OrderNotificationLink(await customer.GetStringAsync("/Notifications"), second, admin: false);
        var customerStalePage = await customer.GetStringAsync(customerStaleLink);
        Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(second, OrderStatus.Processing, stalePendingPage)).StatusCode);
        var processingPage = await reviewer.GetStringAsync(staleLink);
        Assert.Equal([2, 4], OfferedStatuses(processingPage));
        Assert.Contains("/Orders/Cancel", await customer.GetStringAsync(customerStaleLink));
        var staleCustomerPost = await CancelAsCustomerAsync(second, customerStalePage);
        Assert.Equal(HttpStatusCode.Redirect, staleCustomerPost.StatusCode);
        Assert.Contains("alert-danger", await customer.GetStringAsync(staleCustomerPost.Headers.Location!.ToString()));
        Assert.Equal(OrderStatus.Processing, (await CurrentAsync(second)).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(second, OrderStatus.Shipped, processingPage)).StatusCode);
        var shippedPage = await reviewer.GetStringAsync(staleLink);
        Assert.Equal([3, 5], OfferedStatuses(shippedPage));
        Assert.DoesNotContain("/Orders/Cancel", await customer.GetStringAsync(customerStaleLink));

        // A previously rendered notification/order page can still submit an old Cancel choice.
        var stalePost = await ChangeAsync(second, OrderStatus.Canceled, stalePendingPage);
        Assert.Equal(HttpStatusCode.Redirect, stalePost.StatusCode);
        var refreshed = await reviewer.GetStringAsync(stalePost.Headers.Location!.ToString());
        Assert.Contains("alert-danger", refreshed);
        Assert.Contains("أعد تحميل", WebUtility.HtmlDecode(refreshed));
        Assert.Equal(OrderStatus.Shipped, (await CurrentAsync(second)).Status);
        var invalidCustomer = await CancelAsCustomerAsync(second, customerStalePage);
        Assert.Equal(HttpStatusCode.Redirect, invalidCustomer.StatusCode);
        Assert.Contains("alert-danger", await customer.GetStringAsync(invalidCustomer.Headers.Location!.ToString()));
        var forgedFreshVersion = await Post(customer, "/Orders/Cancel", customerStalePage, new()
        {
            ["id"] = second.ToString(),
            ["rowVersion"] = Convert.ToBase64String((await CurrentAsync(second)).RowVersion)
        });
        Assert.Equal(HttpStatusCode.Redirect, forgedFreshVersion.StatusCode);
        Assert.Contains("alert-danger", await customer.GetStringAsync(forgedFreshVersion.Headers.Location!.ToString()));
        Assert.Equal(OrderStatus.Shipped, (await CurrentAsync(second)).Status);

        foreach (var terminal in new[] { OrderStatus.Delivered, OrderStatus.FailedDelivery })
        {
            var orderId = terminal == OrderStatus.Delivered ? second : await CheckoutAsync();
            var link = terminal == OrderStatus.Delivered ? staleLink
                : await OpenAdminOrderNotification(reviewer, orderId);
            if (terminal == OrderStatus.FailedDelivery)
            {
                Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(orderId, OrderStatus.Processing, await reviewer.GetStringAsync(link))).StatusCode);
                Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(orderId, OrderStatus.Shipped, await reviewer.GetStringAsync(link))).StatusCode);
            }
            Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(orderId, terminal, await reviewer.GetStringAsync(link))).StatusCode);
            Assert.Empty(OfferedStatuses(await reviewer.GetStringAsync(link)));
            var terminalCustomerLink = OrderNotificationLink(await customer.GetStringAsync("/Notifications"), orderId, admin: false);
            Assert.DoesNotContain("/Orders/Cancel", await customer.GetStringAsync(terminalCustomerLink));
            var invalid = await ChangeAsync(orderId, OrderStatus.Canceled, stalePendingPage);
            Assert.Equal(HttpStatusCode.Redirect, invalid.StatusCode);
            Assert.Contains("alert-danger", await reviewer.GetStringAsync(invalid.Headers.Location!.ToString()));
            invalidCustomer = await CancelAsCustomerAsync(orderId, customerStalePage);
            Assert.Equal(HttpStatusCode.Redirect, invalidCustomer.StatusCode);
            Assert.Contains("alert-danger", await customer.GetStringAsync(invalidCustomer.Headers.Location!.ToString()));
            Assert.Equal(terminal, (await CurrentAsync(orderId)).Status);
        }

        var processingCancel = await CheckoutAsync();
        var processingLink = await OpenAdminOrderNotification(reviewer, processingCancel);
        Assert.Equal(HttpStatusCode.Redirect, (await ChangeAsync(processingCancel, OrderStatus.Processing,
            await reviewer.GetStringAsync(processingLink))).StatusCode);
        var customerProcessingLink = OrderNotificationLink(await customer.GetStringAsync("/Notifications"), processingCancel, admin: false);
        var customerProcessingPage = await customer.GetStringAsync(customerProcessingLink);
        Assert.Contains("/Orders/Cancel", customerProcessingPage);
        Assert.Equal(HttpStatusCode.Redirect, (await CancelAsCustomerAsync(processingCancel, customerProcessingPage)).StatusCode);
        Assert.Equal(OrderStatus.Canceled, (await CurrentAsync(processingCancel)).Status);
    }

    [Fact]
    public async Task RegistrationNormalAndWeightedCheckout_RecordsSnapshotsAndNotifications()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        await UserAsync(factory, AppRoles.User); // Ensure the normal launch role exists; registration itself uses its real endpoint.
        using var buyer = Client(factory);
        var email = "registration-" + Guid.NewGuid().ToString("N") + "@example.test";
        var page = await buyer.GetStringAsync("/Account/Register");
        var registered = await Post(buyer, "/Account/Register", page, new()
        {
            ["FullName"] = "Registered buyer", ["Email"] = email, ["PhoneNumber"] = "01000000000",
            ["Password"] = "Testing-password123", ["ConfirmPassword"] = "Testing-password123", ["Role"] = "SuperAdmin"
        });
        Assert.Equal(HttpStatusCode.Redirect, registered.StatusCode);
        await using var db = fixture.CreateContext();
        var customer = await db.Users.SingleAsync(x => x.Email == email);
        Assert.NotNull(customer.CreatedAtUtc);
        Assert.False(await (from ur in db.UserRoles join role in db.Roles on ur.RoleId equals role.Id where ur.UserId == customer.Id && role.Name == AppRoles.SuperAdmin select ur).AnyAsync());
        var normal = new Product { Name = "Normal journey", Price = 100, CategoryId = 1 };
        var weighted = new Product { Name = "Weighted journey", SellingMode = SellingMode.ByWeight, PricePerKg = 50, MinKg = .5m, MaxKg = 5m, StepKg = .5m, AllowCutting = true, CuttingFee = 5, CategoryId = 1 };
        db.Products.AddRange(normal, weighted); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await buyer.GetAsync("/Products")).StatusCode);
        page = await buyer.GetStringAsync("/Cart");
        Assert.Equal(HttpStatusCode.OK, (await Post(buyer, "/Cart/AddToCart", page, new() { ["id"] = normal.Id.ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(buyer, "/Cart/AddWeightItem", page, new() { ["productId"] = weighted.Id.ToString(), ["weight"] = "1.5", ["isCutting"] = "true" })).StatusCode);
        page = await buyer.GetStringAsync("/Checkout");
        var result = await Post(buyer, "/Checkout/Submit", page, new()
        {
            ["Name"] = "Registered buyer", ["Phone"] = "01000000000", ["City"] = "Cairo", ["Area"] = "Test", ["Street"] = "Test", ["Building"] = "1",
            ["IdempotencyKey"] = Input(page,"IdempotencyKey"), ["ReviewedTotal"] = Input(page,"ReviewedTotal"), ["ReviewedPromotionId"] = Input(page,"ReviewedPromotionId")
        });
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        var order = await db.Orders.Include(x => x.OrderItems).SingleAsync(x => x.UserId == customer.Id);
        Assert.Equal(180, order.Subtotal); Assert.Equal(15, order.DeliveryFee); Assert.Equal(195, order.Total);
        Assert.Equal(1.5m, order.OrderItems.Single(x => x.ProductId == weighted.Id).SelectedWeightKg);
        Assert.All(order.OrderItems, x => Assert.NotNull(x.CategoryNameSnapshot));
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.OrderId == order.Id));
        Assert.Equal(HttpStatusCode.OK, (await buyer.GetAsync($"/Checkout/InvoicePdf/{order.Id}")).StatusCode);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, string html, Dictionary<string,string> values)
    {
        values["__RequestVerificationToken"] = Token(html);
        return client.PostAsync(path, new FormUrlEncodedContent(values));
    }

    [Fact]
    public async Task LockingAdmin_RejectsAlreadyIssuedCookieImmediately()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var admin = await UserAsync(factory, AppRoles.Admin);
        using var client = Client(factory); await LoginAsync(client, admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Admin/Coupons")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var persisted = (await users.FindByIdAsync(admin.Id))!;
            Assert.True((await users.SetLockoutEndDateAsync(persisted, DateTimeOffset.MaxValue)).Succeeded);
        }
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Admin/Coupons")).StatusCode);
    }

    [Fact]
    public async Task SensitiveOperations_EnforceRolesAndAntiforgery()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var customer = await UserAsync(factory); var admin = await UserAsync(factory, AppRoles.Admin); var super = await UserAsync(factory, AppRoles.SuperAdmin);
        using var buyer = Client(factory); using var reviewer = Client(factory); using var owner = Client(factory);
        await LoginAsync(buyer, customer); await LoginAsync(reviewer, admin); await LoginAsync(owner, super);
        var buyerPage = await buyer.GetStringAsync("/Students");
        var adminPage = await reviewer.GetStringAsync("/Students");
        foreach (var path in new[] { "/Admin/Students/Decide", "/Admin/Students/Transfer", "/Admin/Students/Hold", "/Admin/Students/Eligibility", "/Admin/Coupons/Edit", "/Admin/Refunds/Request", "/Admin/Refunds/Decide", "/Admin/Orders/UpdateStatus", "/Admin/Orders/ConfirmCollection", "/Admin/PharmacyRequests/UpdateStatus", "/Admin/AdminUsers/ToggleLockout" })
        {
            var denied = await Post(buyer, path, buyerPage, new());
            Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
            Assert.Contains("AccessDenied", denied.Headers.Location!.ToString());
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
        }
        foreach (var path in new[] { "/Admin/Students/Transfer", "/Admin/Students/Hold", "/Admin/Students/Eligibility", "/Admin/AdminUsers/ToggleLockout" })
        {
            var denied = await Post(reviewer, path, adminPage, new());
            Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
            Assert.Contains("AccessDenied", denied.Headers.Location!.ToString());
        }
        Assert.Contains("AccessDenied", (await reviewer.GetAsync("/Admin/Audit")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/Admin/Audit")).StatusCode);
    }

    [Fact]
    public async Task SuperAdminProvisioningAndLockout_AuditAtomically_AndFailedAuditRollsBack()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var super = await UserAsync(factory, AppRoles.SuperAdmin);
        await UserAsync(factory, AppRoles.Admin);
        using var owner = Client(factory); await LoginAsync(owner, super);
        var email = "admin-" + Guid.NewGuid().ToString("N") + "@example.test";
        var page = await owner.GetStringAsync("/Admin/AdminUsers/Create");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(owner, "/Admin/AdminUsers/Create", page, new()
        { ["FullName"] = "Created admin", ["Email"] = email, ["Password"] = "Testing-password123", ["ConfirmPassword"] = "Testing-password123", ["Role"] = "Admin" })).StatusCode);
        await using var db = fixture.CreateContext();
        var admin = await db.Users.AsNoTracking().SingleAsync(x => x.Email == email);
        Assert.True(await db.AuditEvents.AnyAsync(x => x.EntityId == admin.Id && x.Action == "Admin.Created"));
        using var reviewer = Client(factory); await LoginAsync(reviewer, admin);
        page = await owner.GetStringAsync("/Admin/AdminUsers");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(owner, "/Admin/AdminUsers/ToggleLockout", page, new() { ["id"] = admin.Id })).StatusCode);
        Assert.True(await db.AuditEvents.AnyAsync(x => x.EntityId == admin.Id && x.Action == "Admin.Disabled"));
        Assert.Equal(HttpStatusCode.Redirect, (await reviewer.GetAsync("/Admin/Coupons")).StatusCode);
        var rollbackEmail = "rollback-" + Guid.NewGuid().ToString("N") + "@example.test";
        using var scope = factory.Services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<EcommerceApp.Services.AdminAccountService>();
        await Assert.ThrowsAsync<DbUpdateException>(() => accounts.CreateAsync(rollbackEmail, "Rollback", "Testing-password123", new string('a', 501)));
        Assert.False(await db.Users.AnyAsync(x => x.Email == rollbackEmail));
    }
}
