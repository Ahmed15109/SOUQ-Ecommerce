using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public class WeightTierConcurrencyTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task DifferentOverlappingRanges_CannotBothCommit()
    {
        await using var db = fixture.CreateContext();
        var product = new Product { Name = "Tier concurrency", CategoryId = 5, SellingMode = SellingMode.ByWeight, MinKg = .5m, MaxKg = 10, StepKg = .5m, PricePerKg = 50 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var service = new ProductWeightTierService(new CommerceTransactionRunner(fixture.Factory));
        async Task<bool> Save(decimal from, decimal to)
        {
            try { await service.SaveAsync(new ProductWeightTier { ProductId = product.Id, FromKg = from, ToKg = to, PricePerKg = 45 }, true); return true; }
            catch (CommerceRuleException) { return false; }
        }
        var results = await Task.WhenAll(Save(1, 3), Save(2, 4));
        Assert.Single(results, x => x);
        Assert.Equal(1, await db.ProductWeightTiers.CountAsync(x => x.ProductId == product.Id));
    }
}
