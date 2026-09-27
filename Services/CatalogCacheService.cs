using System.Text.Json;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;

namespace EcommerceApp.Services;

public sealed class CatalogCacheService(
    AppDbContext db,
    IDistributedCache cache,
    ILogger<CatalogCacheService> logger)
{
    private const string HomeKey = "catalog:v2:home";
    private const string CategoriesKey = "catalog:v2:categories";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<HomeCatalogSnapshot> GetHomeAsync(CancellationToken cancellationToken = default)
    {
        var cached = await ReadAsync<HomeCatalogSnapshot>(HomeKey, cancellationToken);
        if (cached != null) return cached;

        var categories = await db.Categories.AsNoTracking()
            .OrderBy(category => category.Id)
            .Take(24)
            .Select(category => new HomeCategorySnapshot
            {
                Id = category.Id,
                Name = category.Name,
                IconKey = category.IconKey,
                IconClass = category.IconClass,
                IconColor = category.IconColor,
                IconBgColor = category.IconBgColor,
                IsCore = category.IsCore,
                ProductCount = category.Products.Count
            })
            .ToListAsync(cancellationToken);

        var featured = await db.Products.AsNoTracking()
            .Where(product => product.IsFeatured)
            .OrderByDescending(product => product.Id)
            .Select(product => new Product
            {
                Id = product.Id,
                Name = product.Name,
                ImageUrl = product.ImageUrl,
                CategoryId = product.CategoryId,
                Price = product.Price,
                SellingMode = product.SellingMode,
                PricePerKg = product.PricePerKg,
                MinKg = product.MinKg
            })
            .Take(8)
            .ToListAsync(cancellationToken);

        var sections = await db.Categories.AsNoTracking()
            .Where(category => category.Products.Any())
            .OrderBy(category => category.Id)
            .Take(4)
            .Select(category => new CategoryProductSectionViewModel
            {
                CategoryId = category.Id,
                Name = category.Name,
                Products = category.Products
                    .OrderByDescending(product => product.IsFeatured)
                    .ThenBy(product => product.Id)
                    .Take(6)
                    .Select(product => new Product
                    {
                        Id = product.Id,
                        Name = product.Name,
                        ImageUrl = product.ImageUrl,
                        CategoryId = product.CategoryId,
                        Price = product.Price,
                        SellingMode = product.SellingMode,
                        PricePerKg = product.PricePerKg,
                        MinKg = product.MinKg
                    }).ToList()
            })
            .ToListAsync(cancellationToken);

        var snapshot = new HomeCatalogSnapshot
        {
            Categories = categories,
            FeaturedProducts = featured,
            ProductSections = sections
        };
        // Do not preserve a transient empty-catalog state during seed/import operations.
        if (featured.Count != 0 || sections.Count != 0)
            await WriteAsync(HomeKey, snapshot, TimeSpan.FromMinutes(2), cancellationToken);
        return snapshot;
    }

    public async Task<List<CategorySummaryViewModel>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        var cached = await ReadAsync<List<CategorySummaryViewModel>>(CategoriesKey, cancellationToken);
        if (cached != null) return cached;

        var categories = await db.Categories.AsNoTracking()
            .OrderBy(category => category.Id)
            .Select(category => new CategorySummaryViewModel
            {
                Id = category.Id,
                Name = category.Name,
                ProductCount = category.Products.Count
            })
            .ToListAsync(cancellationToken);
        await WriteAsync(CategoriesKey, categories, TimeSpan.FromMinutes(5), cancellationToken);
        return categories;
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.WhenAll(
                cache.RemoveAsync(HomeKey, cancellationToken),
                cache.RemoveAsync(CategoriesKey, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A cache outage must not turn a committed catalog update into an HTTP 500.
            logger.LogWarning(exception, "Catalog cache invalidation failed; entries will expire naturally.");
        }
    }

    private async Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken)
    {
        try
        {
            var json = await cache.GetStringAsync(key, cancellationToken);
            return json == null ? default : JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Catalog cache read failed for {CacheKey}; using SQL Server.", key);
            return default;
        }
    }

    private async Task WriteAsync<T>(
        string key,
        T value,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        try
        {
            await cache.SetStringAsync(
                key,
                JsonSerializer.Serialize(value, JsonOptions),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Catalog cache write failed for {CacheKey}; the request will continue.", key);
        }
    }
}

public sealed class HomeCatalogSnapshot
{
    public List<HomeCategorySnapshot> Categories { get; init; } = [];
    public List<Product> FeaturedProducts { get; init; } = [];
    public List<CategoryProductSectionViewModel> ProductSections { get; init; } = [];
}

public sealed class HomeCategorySnapshot
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? IconKey { get; init; }
    public string? IconClass { get; init; }
    public string? IconColor { get; init; }
    public string? IconBgColor { get; init; }
    public bool IsCore { get; init; }
    public int ProductCount { get; init; }
}
