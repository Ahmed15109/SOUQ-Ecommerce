using System.Net;
using EcommerceApp.Areas.Admin.Controllers;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CategoryDeletion_DependsOnProducts_NotCoreFlag(bool core, bool hasProducts)
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var admin = Client(factory);
        await LoginAsync(admin, await UserAsync(factory, AppRoles.Admin));
        await using var db = fixture.CreateContext();
        var category = new Category { Name = "Delete-" + Guid.NewGuid().ToString("N"), IsCore = core };
        var unrelated = new Category { Name = "Keep-" + Guid.NewGuid().ToString("N") };
        var otherProduct = new Product { Name = "Unrelated", Price = 15, Category = unrelated };
        db.Categories.Add(category); db.Products.Add(otherProduct);
        if (hasProducts) db.Products.Add(new Product { Name = "Keep product", Category = category, Price = 20 });
        await db.SaveChangesAsync();
        var productIds = await db.Products.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        var categoryIds = await db.Categories.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        var page = await admin.GetStringAsync($"/Admin/Categories/Delete/{category.Id}");
        Assert.Equal(!hasProducts, page.Contains("تأكيد حذف القسم"));
        // A direct POST with hostile UI flags must still use persisted relationships.
        var response = await Post(admin, "/Admin/Categories/Delete", page, new()
        { ["id"] = category.Id.ToString(), ["IsCore"] = "false", ["ProductCount"] = "0", ["CanDelete"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(hasProducts, await db.Categories.AsNoTracking().AnyAsync(x => x.Id == category.Id));
        Assert.Equal(productIds, await db.Products.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal(categoryIds.Where(id => hasProducts || id != category.Id),
            await db.Categories.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        var result = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Categories"));
        Assert.Contains(hasProducts ? "لا يمكن حذف القسم لأنه يحتوي على منتجات." : "تم حذف القسم بنجاح.", result);
    }

    [Fact]
    public async Task CategoryMutations_RejectAnonymousCustomersAndForgedTokens()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var anonymous = Client(factory); using var customer = Client(factory); using var admin = Client(factory);
        await LoginAsync(customer, await UserAsync(factory));
        await LoginAsync(admin, await UserAsync(factory, AppRoles.SuperAdmin));
        await using var db = fixture.CreateContext();
        var category = new Category { Name = "Protected-" + Guid.NewGuid().ToString("N"), IsCore = true };
        db.Categories.Add(category); await db.SaveChangesAsync();
        foreach (var action in new[] { "Delete", "Edit", "Create" })
        {
            var url = $"/Admin/Categories/{action}/{category.Id}";
            Assert.Contains("Login", (await anonymous.PostAsync(url, new FormUrlEncodedContent([]))).Headers.Location!.ToString());
            Assert.Contains("AccessDenied", (await customer.PostAsync(url, new FormUrlEncodedContent([]))).Headers.Location!.ToString());
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(url, new FormUrlEncodedContent([]))).StatusCode);
        }
        var foreignToken = Token(await customer.GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/Admin/Categories/Delete", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["id"] = category.Id.ToString(), ["__RequestVerificationToken"] = foreignToken }))).StatusCode);
        Assert.Contains("AccessDenied", (await customer.GetAsync($"/Admin/Categories/Delete/{category.Id}")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Admin/Categories/Delete/{category.Id}")).StatusCode);
        Assert.True(await db.Categories.AsNoTracking().AnyAsync(x => x.Id == category.Id)); // GET is never a mutation.
    }
}

[Collection("SqlServer")]
public sealed class CategoryDeletionSqlTests(SqlServerFixture fixture)
{
    private static CategoriesController Controller(AppDbContext db) => new(db)
    { TempData = new TempDataDictionary(new DefaultHttpContext(), new TempDataProvider()) };

    [Fact]
    public async Task ActualSeededCoreCategory_CanBeDeleted_WithoutTouchingOtherSeedsOrPromotion()
    {
        await using var isolated = new SqlServerFixture();
        await isolated.InitializeAsync();
        await using var db = isolated.CreateContext();
        Assert.True((await db.Categories.FindAsync(1))!.IsCore);
        Assert.IsType<RedirectToActionResult>(await Controller(db).DeleteConfirmed(1));
        Assert.False(await db.Categories.AnyAsync(x => x.Id == 1));
        Assert.Equal(4, await db.Categories.CountAsync());
        Assert.True(await db.Promotions.AnyAsync(x => x.Id == Promotion.StudentPromotionId));
    }

    [Fact]
    public async Task ProductAddedBetweenValidationAndSave_IsPreserved_AndDeletionHasUsefulError()
    {
        await using var setup = fixture.CreateContext();
        var category = new Category { Name = "Race-" + Guid.NewGuid().ToString("N"), IsCore = true };
        setup.Categories.Add(category); await setup.SaveChangesAsync();
        var interceptor = new BeforeDelete(async () =>
        {
            await using var concurrent = fixture.CreateContext();
            concurrent.Products.Add(new Product { Name = "Concurrent product", CategoryId = category.Id, Price = 25 });
            await concurrent.SaveChangesAsync();
        });
        await using var db = WithInterceptor(interceptor);
        var controller = Controller(db);
        await controller.DeleteConfirmed(category.Id);
        Assert.Equal("لا يمكن حذف القسم لأنه يحتوي على منتجات.", controller.TempData["Error"]);
        Assert.True(await setup.Categories.AsNoTracking().AnyAsync(x => x.Id == category.Id));
        Assert.Single(await setup.Products.Where(x => x.CategoryId == category.Id).ToListAsync());
        Assert.DoesNotContain(db.ChangeTracker.Entries(), x => x.State == EntityState.Deleted);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            setup.Categories.Where(x => x.Id == category.Id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task ConcurrentCategoryEdit_IsNotDeleted()
    {
        await using var setup = fixture.CreateContext();
        var category = new Category { Name = "Before-" + Guid.NewGuid().ToString("N") };
        setup.Categories.Add(category); await setup.SaveChangesAsync();
        var renamed = "After-" + Guid.NewGuid().ToString("N");
        await using var db = WithInterceptor(new BeforeDelete(async () =>
        {
            await using var concurrent = fixture.CreateContext();
            await concurrent.Categories.Where(x => x.Id == category.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Name, renamed));
        }));
        var controller = Controller(db);
        await controller.DeleteConfirmed(category.Id);
        Assert.Contains("تم تغيير القسم", Assert.IsType<string>(controller.TempData["Error"]));
        Assert.Equal(renamed, await setup.Categories.Where(x => x.Id == category.Id).Select(x => x.Name).SingleAsync());
    }

    [Fact]
    public async Task AdditionalPersistedRestrictiveRelationship_BlocksWithoutCascade()
    {
        // Test-only schema in a newly generated database; never application configuration.
        await using var isolated = new SqlServerFixture(); await isolated.InitializeAsync();
        await using var db = isolated.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE CategoryDependencyProbe (Id int PRIMARY KEY, CategoryId int NOT NULL REFERENCES Categories(Id)); INSERT INTO CategoryDependencyProbe VALUES (1, 1)");
        var controller = Controller(db);
        await controller.DeleteConfirmed(1);
        Assert.Equal("لا يمكن حذف القسم لوجود بيانات مرتبطة به.", controller.TempData["Error"]);
        Assert.True(await db.Categories.AnyAsync(x => x.Id == 1));
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM CategoryDependencyProbe").SingleAsync());
    }

    [Fact]
    public void CategoryForeignKeys_AreRestrictive_AndOrderHistoryUsesSnapshots()
    {
        using var db = fixture.CreateContext();
        var references = db.Model.FindEntityType(typeof(Category))!.GetReferencingForeignKeys().ToList();
        var relationship = Assert.Single(references);
        Assert.Equal(typeof(Product), relationship.DeclaringEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, relationship.DeleteBehavior);
    }

    private AppDbContext WithInterceptor(SaveChangesInterceptor interceptor) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer(fixture.ConnectionString).AddInterceptors(interceptor).Options);

    private sealed class BeforeDelete(Func<Task> mutation) : SaveChangesInterceptor
    {
        private bool _ran;
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_ran && eventData.Context!.ChangeTracker.Entries<Category>().Any(x => x.State == EntityState.Deleted))
            { _ran = true; await mutation(); }
            return result;
        }
    }

    private sealed class TempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}

