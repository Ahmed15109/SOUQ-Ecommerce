using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task Catalog_HandlesEmptyData_SearchPaginationPricesFavoritesAndBoundedSections()
    {
        await using var isolated = new SqlServerFixture(); await isolated.InitializeAsync();
        var queries = new CatalogQueryCounter();
        await using var factory = new Factory(isolated.ConnectionString).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddDbContext<AppDbContext>(options => options.AddInterceptors(queries))));
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var empty = await client.GetStringAsync("/");
        Assert.Contains("لا توجد منتجات للعرض حاليًا", empty);
        Assert.DoesNotContain("id=\"featured-title\"", empty);
        Assert.DoesNotContain("data-product-section=", empty);
        Assert.Contains("/PharmacyRequests/Create", empty);

        await using var db = isolated.CreateContext();
        var categories = Enumerable.Range(0, 6).Select(i => new Category { Name = "Catalog category " + i }).ToArray();
        var emptyCategory = new Category { Name = "Empty category " + Guid.NewGuid().ToString("N") };
        db.Categories.AddRange(categories); await db.SaveChangesAsync();
        db.Categories.Add(emptyCategory); await db.SaveChangesAsync();
        var products = categories.SelectMany((category, index) => Enumerable.Range(0, 14)
            .Select(i => new Product { Name = $"Catalog {index}-{i}", CategoryId = category.Id, Price = 27.50m, IsFeatured = i < 2 && index < 4,
                Description = "Searchable description", ImageUrl = "" })).ToList();
        var weighted = products[0]; weighted.Name = "منتج بالوزن طويل الاسم لاختبار التفاف النص";
        weighted.SellingMode = SellingMode.ByWeight; weighted.PricePerKg = 51.25m;
        weighted.MinKg = .5m; weighted.MaxKg = 5; weighted.StepKg = .5m;
        db.Products.AddRange(products); await db.SaveChangesAsync();
        queries.Commands.Clear();
        var home = await client.GetStringAsync("/");
        var catalogCommands = queries.Commands.Where(sql => sql.Contains("[Products]") || sql.Contains("[Categories]")).ToList();
        Assert.Equal(3, catalogCommands.Count); // categories/counts, featured, bounded sections; no N+1
        Assert.Equal(4, Regex.Matches(home, "data-product-section=").Count);
        var rows = Regex.Matches(home, "<div id=\"category-products-[^\"]+\"[\\s\\S]*?</section>");
        Assert.Equal(4, rows.Count);
        Assert.All(rows.Cast<Match>(), row => Assert.Equal(6, Regex.Matches(row.Value, "data-product-id=").Count));
        Assert.Equal(32, Regex.Matches(home, "data-product-id=").Count); // 8 featured + 4 × 6
        Assert.DoesNotContain("data-product-section=\"1\"", home); // seeded but empty
        Assert.DoesNotContain("<del", home); // no invented product promotions
        Assert.Contains(51.25m.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("ar-EG")), WebUtility.HtmlDecode(home));
        Assert.Contains("يباع بالوزن", home);
        Assert.Contains("product-image-placeholder", home);
        Assert.Contains("/Students", home);
        Assert.Contains($"/Products/ConfigureWeight/{weighted.Id}", home);
        Assert.DoesNotContain("أقل من 25", home); Assert.DoesNotContain("أعلى خصم", home);

        var categoryPage = await client.GetStringAsync($"/Products?categoryId={categories[0].Id}&search=Searchable");
        Assert.Equal(12, Regex.Matches(categoryPage, "data-product-id=").Count);
        Assert.Contains("page=2", categoryPage);
        Assert.Contains("search=Searchable", WebUtility.HtmlDecode(categoryPage));
        Assert.Contains($"name=\"categoryId\" value=\"{categories[0].Id}\"", categoryPage);
        Assert.Contains("aria-current=\"page\"", categoryPage);
        Assert.DoesNotContain("Catalog 1-", categoryPage);
        var secondPage = await client.GetStringAsync($"/Products?categoryId={categories[0].Id}&search=Searchable&page=2");
        Assert.Equal(2, Regex.Matches(secondPage, "data-product-id=").Count);
        var noMatch = await client.GetStringAsync($"/Products?categoryId={categories[0].Id}&search=NoSuchProduct");
        Assert.Empty(Regex.Matches(noMatch, "data-product-id=").Cast<Match>());
        Assert.Contains("NoSuchProduct", noMatch);
        Assert.Contains("مسح البحث", noMatch);
        Assert.Contains("لا توجد منتجات هنا حاليًا",
            WebUtility.HtmlDecode(await client.GetStringAsync($"/Products?categoryId={emptyCategory.Id}")));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Products?categoryId=2147483647")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/Favorites/Toggle", home, new() { ["id"] = weighted.Id.ToString() })).StatusCode);
        var favoriteHome = await client.GetStringAsync("/");
        var favoriteCards = Regex.Matches(favoriteHome, $"<article[^>]*data-product-id=\"{weighted.Id}\"[\\s\\S]*?</article>");
        Assert.Equal(2, favoriteCards.Count);
        Assert.All(favoriteCards.Cast<Match>(), card => Assert.Contains("aria-pressed=\"true\"", card.Value));
        Assert.Contains("يباع بالوزن", await client.GetStringAsync("/Favorites"));
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync($"/Products/ConfigureWeight/{weighted.Id}")).StatusCode);
    }

    private sealed class CatalogQueryCounter : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Commands.Add(command.CommandText); return ValueTask.FromResult(result); }
    }
}

