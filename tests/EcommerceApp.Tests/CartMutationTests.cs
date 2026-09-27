using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class CartMutationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task ReplayedQuantity_ReturnsCurrentOwnedLineTotalWithoutRepeatingWrite()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var product = new Product { Name = "Quantity retry", Price = 25, CategoryId = 1 };
        db.Products.Add(product); await db.SaveChangesAsync();
        var service = new CartMutationService(new CommerceTransactionRunner(fixture.Factory), new ProductPricingService(), TimeProvider.System);
        await service.AddAsync(user.Id, product.Id, null, false, Guid.NewGuid());
        var item = await db.DbCartItems.SingleAsync(x => x.Cart.UserId == user.Id);
        var operationId = Guid.NewGuid();
        await service.QuantityAsync(user.Id, item.Id, 2, operationId);
        await service.QuantityAsync(user.Id, item.Id, 3, Guid.NewGuid());
        var replay = await service.QuantityAsync(user.Id, item.Id, 2, operationId);
        Assert.Equal(3, replay.Count); Assert.Equal(75, replay.ItemTotal);
        Assert.Equal(75, replay.CartTotal);
    }

    [Fact]
    public async Task ReplayedIncrementAfterOtherWrites_IsAppliedExactlyOnce()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var product = new Product { Name = "Cart retries", Price = 25, CategoryId = 1 };
        db.Products.Add(product); await db.SaveChangesAsync();
        var service = new CartMutationService(new CommerceTransactionRunner(fixture.Factory), new ProductPricingService(), TimeProvider.System);
        var first = Guid.NewGuid();
        await service.AddAsync(user.Id, product.Id, null, false, first);
        await service.AddAsync(user.Id, product.Id, null, false, Guid.NewGuid());
        var retried = await service.AddAsync(user.Id, product.Id, null, false, first);
        Assert.Equal(2, retried.Count); Assert.Equal(50, retried.CartTotal);
        Assert.Equal(2, await db.CartMutations.CountAsync(x => x.CustomerKey == PromotionService.CustomerKey(user.Id)));
    }
}
