using System.Net;
using System.Security.Claims;
using EcommerceApp.Authorization;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceApp.Tests;

public sealed class OperationsAdminPermissionMatrixTests
{
    private static ClaimsPrincipal Principal(string role) => new(
        new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));

    [Fact]
    public void OperationsAdmin_HasOperationalPermissionsButNotPrivilegedPermissions()
    {
        var user = Principal(AppRoles.OperationsAdmin);
        var allowed = new[]
        {
            AppPermissions.ViewDashboard, AppPermissions.ManageOrders,
            AppPermissions.ManageOrderPayments, AppPermissions.ManageProducts,
            AppPermissions.AddProducts, AppPermissions.EditProducts,
            AppPermissions.ManageCategories, AppPermissions.ManageInventory,
            AppPermissions.ViewCustomers, AppPermissions.ManageStoreContent
        };
        var denied = new[]
        {
            AppPermissions.DeleteProducts, AppPermissions.DeleteCategories,
            AppPermissions.ManageAdministrators, AppPermissions.ManageSystemSettings,
            AppPermissions.ManageReports, AppPermissions.ManageRefunds,
            AppPermissions.ManageSensitiveUsers
        };

        Assert.All(allowed, permission => Assert.True(AppPermissionMatrix.HasPermission(user, permission), permission));
        Assert.All(denied, permission => Assert.False(AppPermissionMatrix.HasPermission(user, permission), permission));
        Assert.All(AppPermissions.All, permission =>
            Assert.True(AppPermissionMatrix.HasPermission(Principal(AppRoles.SuperAdmin), permission), permission));
    }
}

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task OperationsAdmin_DirectRequestsEnforceTheAuthorizationMatrix()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var operations = await UserAsync(factory, AppRoles.OperationsAdmin);
        var super = await UserAsync(factory, AppRoles.SuperAdmin);
        var buyer = await UserAsync(factory);
        int productId, categoryId, emptyCategoryId, orderId;
        await using (var db = fixture.CreateContext())
        {
            var category = new Category { Name = "Ops-" + Guid.NewGuid().ToString("N") };
            var emptyCategory = new Category { Name = "Empty-" + Guid.NewGuid().ToString("N") };
            db.Categories.AddRange(category, emptyCategory);
            await db.SaveChangesAsync();
            var product = new Product { Name = "Operations product", Description = "Test", Price = 50, CategoryId = category.Id };
            var order = new Order
            {
                UserId = buyer.Id, FullName = "Operations customer", Phone = "01000000000",
                City = "Cairo", Area = "Test", Street = "Test", Building = "1",
                Subtotal = 50, DeliveryFee = 15, Total = 65, PricingVersion = 1
            };
            db.AddRange(product, order);
            await db.SaveChangesAsync();
            productId = product.Id; categoryId = category.Id; emptyCategoryId = emptyCategory.Id; orderId = order.Id;
        }

        using var employee = Client(factory);
        using var owner = Client(factory);
        await LoginAsync(employee, operations);
        await LoginAsync(owner, super);

        foreach (var path in new[]
        {
            "/Admin", "/Admin/Orders", $"/Admin/Orders/Details/{orderId}",
            "/Admin/Products", "/Admin/Products/Create", $"/Admin/Products/Edit/{productId}",
            "/Admin/Categories", $"/Admin/Categories/Edit/{categoryId}",
            "/Admin/Reports/Customers", "/Admin/Coupons", "/Admin/PharmacyRequests"
        })
            Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync(path)).StatusCode);

        var productsHtml = WebUtility.HtmlDecode(await employee.GetStringAsync("/Admin/Products"));
        Assert.Contains("منتج جديد", productsHtml);
        Assert.Contains("title=\"تعديل\"", productsHtml);
        Assert.DoesNotContain("title=\"حذف\"", productsHtml);
        var dashboardHtml = WebUtility.HtmlDecode(await employee.GetStringAsync("/Admin"));
        Assert.Contains("مسؤول العمليات", dashboardHtml);
        Assert.DoesNotContain("/Admin/AdminUsers", dashboardHtml);
        Assert.DoesNotContain("/Admin/Audit", dashboardHtml);

        foreach (var path in new[]
        {
            $"/Admin/Products/Delete/{productId}", $"/Admin/Categories/Delete/{emptyCategoryId}",
            "/Admin/AdminUsers", "/Admin/AdminUsers/Create", "/Admin/Audit",
            "/Admin/Reports", "/Admin/Students"
        })
            AssertAccessDenied(await employee.GetAsync(path), path);

        AssertAccessDenied(await employee.PostAsync($"/Admin/Products/Delete/{productId}", new FormUrlEncodedContent([])), "POST product delete");
        AssertAccessDenied(await employee.PostAsync($"/Admin/Categories/Delete/{emptyCategoryId}", new FormUrlEncodedContent([])), "POST category delete");
        var escalationEmail = "escalation-" + Guid.NewGuid().ToString("N") + "@example.test";
        var escalationPassword = $"T-{Guid.NewGuid():N}-a1";
        AssertAccessDenied(await employee.PostAsync("/Admin/AdminUsers/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Escalation attempt", ["Email"] = escalationEmail,
            ["Password"] = escalationPassword, ["ConfirmPassword"] = escalationPassword,
            ["Role"] = AppRoles.SuperAdmin
        })), "POST administrator creation");

        await using (var read = fixture.CreateContext())
        {
            Assert.True(await read.Products.AnyAsync(x => x.Id == productId));
            Assert.True(await read.Categories.AnyAsync(x => x.Id == emptyCategoryId));
            Assert.False(await read.Users.AnyAsync(x => x.Email == escalationEmail));
        }

        var orderPage = await employee.GetStringAsync($"/Admin/Orders/Details/{orderId}");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(employee, "/Admin/Orders/UpdateStatus", orderPage, new()
        {
            ["id"] = orderId.ToString(), ["status"] = ((int)OrderStatus.Processing).ToString(),
            ["rowVersion"] = Input(orderPage, "rowVersion")
        })).StatusCode);
        await using (var read = fixture.CreateContext())
            Assert.Equal(OrderStatus.Processing, (await read.Orders.AsNoTracking().SingleAsync(x => x.Id == orderId)).Status);

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/Admin/AdminUsers")).StatusCode);
        var deleteProductPage = await owner.GetStringAsync($"/Admin/Products/Delete/{productId}");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(owner, $"/Admin/Products/Delete/{productId}", deleteProductPage, new()
        {
            ["id"] = productId.ToString()
        })).StatusCode);
        var deleteCategoryPage = await owner.GetStringAsync($"/Admin/Categories/Delete/{emptyCategoryId}");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(owner, $"/Admin/Categories/Delete/{emptyCategoryId}", deleteCategoryPage, new()
        {
            ["id"] = emptyCategoryId.ToString()
        })).StatusCode);
        await using (var read = fixture.CreateContext())
        {
            Assert.False(await read.Products.AnyAsync(x => x.Id == productId));
            Assert.False(await read.Categories.AnyAsync(x => x.Id == emptyCategoryId));
        }
    }

    [Fact]
    public async Task ManageAdministrators_IsPagedAndNewStaffMustChangeTemporaryPassword()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var super = await UserAsync(factory, AppRoles.SuperAdmin);
        using var owner = Client(factory);
        await LoginAsync(owner, super);
        using (var scope = factory.Services.CreateScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            if (!await roles.RoleExistsAsync(AppRoles.OperationsAdmin))
                Assert.True((await roles.CreateAsync(new IdentityRole(AppRoles.OperationsAdmin))).Succeeded);
        }

        var createPage = await owner.GetStringAsync("/Admin/AdminUsers/Create");
        var email = "operations-" + Guid.NewGuid().ToString("N") + "@example.test";
        var temporaryPassword = $"T-{Guid.NewGuid():N}-a1";
        Assert.Equal(HttpStatusCode.Redirect, (await Post(owner, "/Admin/AdminUsers/Create", createPage, new()
        {
            ["FullName"] = "Operations administrator", ["Email"] = email,
            ["Password"] = temporaryPassword, ["ConfirmPassword"] = temporaryPassword,
            ["Role"] = AppRoles.OperationsAdmin
        })).StatusCode);

        await using (var db = fixture.CreateContext())
        {
            var operationsRole = await db.Roles.SingleAsync(x => x.Name == AppRoles.OperationsAdmin);
            var bulk = Enumerable.Range(0, 24).Select(index => new ApplicationUser
            {
                Id = Guid.NewGuid().ToString("N"), UserName = $"paged-{index:D2}-{Guid.NewGuid():N}@example.test",
                Email = $"paged-{index:D2}-{Guid.NewGuid():N}@example.test", FullName = "Paged operations",
                NormalizedUserName = Guid.NewGuid().ToString("N"), NormalizedEmail = Guid.NewGuid().ToString("N"),
                SecurityStamp = Guid.NewGuid().ToString("N"), EmailConfirmed = true
            }).ToArray();
            db.Users.AddRange(bulk);
            db.UserRoles.AddRange(bulk.Select(user => new IdentityUserRole<string> { UserId = user.Id, RoleId = operationsRole.Id }));
            await db.SaveChangesAsync();
            Assert.True((await db.Users.AsNoTracking().SingleAsync(x => x.Email == email)).MustChangePassword);
        }

        var list = await owner.GetStringAsync("/Admin/AdminUsers?pageSize=5");
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(list, "data-admin-user-id=").Count);

        using var newStaff = Client(factory);
        var login = await newStaff.GetStringAsync("/Account/Login");
        var response = await newStaff.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email, ["Password"] = temporaryPassword, ["__RequestVerificationToken"] = Token(login)
        }));
        Assert.Equal("/Account/ChangePassword", response.Headers.Location?.OriginalString);
        Assert.Equal("/Account/ChangePassword", (await newStaff.GetAsync("/Admin")).Headers.Location?.OriginalString);
    }

    private static void AssertAccessDenied(HttpResponseMessage response, string path)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}
