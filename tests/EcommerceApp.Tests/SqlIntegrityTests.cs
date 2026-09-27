using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class SqlIntegrityTests(SqlServerFixture database)
{
    [Fact]
    public async Task TrackedAuditEvents_CannotBeEditedOrDeleted()
    {
        await using var context = database.CreateContext();
        var audit = new AuditEvent { ActorId = "test", Action = "Test", EntityType = "Test", EntityId = "1", AtUtc = DateTime.UtcNow };
        context.AuditEvents.Add(audit); await context.SaveChangesAsync();
        audit.Details = "Changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.Entry(audit).State = EntityState.Unchanged;
        context.AuditEvents.Remove(audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Migrations_EnforceCartOwnerUniquenessInSql()
    {
        var user = await database.AddUserAsync();
        await using var context = database.CreateContext();
        context.Carts.AddRange(new Cart { UserId = user.Id }, new Cart { UserId = user.Id });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task SqlRowVersion_RejectsAStaleProductEdit()
    {
        int id;
        await using (var setup = database.CreateContext())
        {
            var product = new Product { Name = "Concurrency", CategoryId = 1, Price = 25 };
            setup.Products.Add(product);
            await setup.SaveChangesAsync();
            id = product.Id;
        }
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var a = await first.Products.SingleAsync(p => p.Id == id);
        var b = await second.Products.SingleAsync(p => p.Id == id);
        a.Price = 30;
        await first.SaveChangesAsync();
        b.Price = 35;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task WeightedPrice_RemainsIdenticalAfterSqlSnapshotRoundtrip()
    {
        var user = await database.AddUserAsync();
        var pricing = new ProductPricingService();
        var product = new Product
        {
            Name = "Fractional weighted price", CategoryId = 5, SellingMode = SellingMode.ByWeight,
            MinKg = .5m, MaxKg = 2m, StepKg = .5m, PricePerKg = 75.55m
        };
        int itemId;
        await using (var setup = database.CreateContext())
        {
            setup.Products.Add(product);
            var price = pricing.Calculate(product, .5m);
            var cart = new Cart { UserId = user.Id };
            setup.Carts.Add(cart);
            await setup.SaveChangesAsync();
            var item = new DbCartItem
            {
                CartId = cart.Id, ProductId = product.Id, Quantity = 1,
                UnitPriceSnapshot = price.UnitPrice, SelectedWeightKg = .5m,
                SelectedPricePerKg = price.SelectedPricePerKg
            };
            setup.DbCartItems.Add(item);
            await setup.SaveChangesAsync();
            itemId = item.Id;
        }
        await using var read = database.CreateContext();
        var persisted = await read.DbCartItems.SingleAsync(i => i.Id == itemId);
        Assert.Equal(pricing.Calculate(product, .5m).UnitPrice, persisted.UnitPriceSnapshot);
        Assert.Equal(37.78m, persisted.UnitPriceSnapshot);
    }
}
