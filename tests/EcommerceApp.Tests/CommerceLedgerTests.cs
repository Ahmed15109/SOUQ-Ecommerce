using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public class CommerceLedgerTests(SqlServerFixture fixture)
{
    private CommerceTransactionRunner Transactions => new(fixture.Factory);
    private PromotionService Promotions => new(TimeProvider.System);
    private RefundService Refunds => new(Transactions, TimeProvider.System);
    private OrderLifecycleService Lifecycle => new(Transactions, TimeProvider.System);

    private async Task<string> StudentAsync()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        db.StudentIdentities.Add(new StudentIdentity { CurrentUserId = user.Id, Fingerprint = Guid.NewGuid().ToString("N"), VerifiedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return user.Id;
    }

    private Task<int> ReserveAsync(string user, string? coupon = null) => Transactions.ExecuteAsync(async db =>
    {
        var quote = await Promotions.QuoteAsync(db, user, [200m], coupon, true);
        var order = new Order
        {
            UserId = user, FullName = "Test Customer", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1",
            OrderItems = [new OrderItem { ProductId = 999999, ProductName = "Historic item", UnitPrice = 200, Quantity = 1, LineTotal = 200, CategoryIdSnapshot = 1, CategoryNameSnapshot = "Original category" }]
        };
        Promotions.Apply(order, quote, user);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    });

    private async Task<Order> ReadAsync(int id)
    {
        await using var db = fixture.CreateContext();
        return await db.Orders.AsNoTracking().Include(x => x.OrderItems).Include(x => x.Promotion).SingleAsync(x => x.Id == id);
    }

    private async Task CompleteAsync(int id)
    {
        foreach (var state in new[] { OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Delivered })
        {
            var order = await ReadAsync(id);
            await Lifecycle.TransitionAsync(id, state, order.RowVersion, "test-admin");
        }
        var delivered = await ReadAsync(id);
        Assert.Null(delivered.CompletedAtUtc);
        if (delivered.Promotion != null) Assert.Equal(RedemptionState.Reserved, delivered.Promotion.State);
        await Lifecycle.ConfirmCollectionAsync(id, delivered.RowVersion, "test-admin");
    }

    private async Task ConfirmRefundAsync(int orderId, int refundId)
    {
        await using var db = fixture.CreateContext();
        var refund = await db.Refunds.AsNoTracking().SingleAsync(x => x.Id == refundId);
        await Refunds.DecideAsync(orderId, refundId, true, "cash-" + Guid.NewGuid().ToString("N"), refund.RowVersion, "test-admin");
    }

    [Fact]
    public async Task ConcurrentStudentOrders_ReserveAtMostTen_ThenOrdinaryPrice()
    {
        var student = await StudentAsync();
        var ids = await Task.WhenAll(Enumerable.Range(0, 14).Select(_ => ReserveAsync(student)));
        await using var db = fixture.CreateContext();
        var orders = await db.Orders.Where(x => ids.Contains(x.Id)).Include(x => x.Promotion).ToListAsync();
        Assert.Equal(10, orders.Count(x => x.DiscountTotal == 20 && x.Total == 195));
        Assert.Equal(4, orders.Count(x => x.DiscountTotal == 0 && x.Total == 215));
        Assert.All(orders, x => Assert.NotNull(x.StudentIdentityId));
        Assert.Equal(10, await db.OrderPromotions.CountAsync(x => ids.Contains(x.OrderId) && x.State == RedemptionState.Reserved));
        foreach (var order in orders.Where(x => x.Promotion != null)) await CompleteAsync(order.Id);
        Assert.Equal(10, await db.OrderPromotions.CountAsync(x => ids.Contains(x.OrderId) && x.State == RedemptionState.Consumed));
        Assert.Equal(215, (await ReadAsync(await ReserveAsync(student))).Total);
    }

    [Theory]
    [InlineData(OrderStatus.Canceled)]
    [InlineData(OrderStatus.FailedDelivery)]
    public async Task UncompletedTerminalOrder_ReleasesStudentReservationOnce(OrderStatus terminal)
    {
        var student = await StudentAsync();
        var id = await ReserveAsync(student);
        var initial = await ReadAsync(id);
        await Assert.ThrowsAsync<CommerceRuleException>(() => Lifecycle.ConfirmCollectionAsync(id, initial.RowVersion, "test-admin"));
        if (terminal == OrderStatus.FailedDelivery)
        {
            await Lifecycle.TransitionAsync(id, OrderStatus.Processing, (await ReadAsync(id)).RowVersion, "test-admin");
            await Lifecycle.TransitionAsync(id, OrderStatus.Shipped, (await ReadAsync(id)).RowVersion, "test-admin");
        }
        await Lifecycle.TransitionAsync(id, terminal, (await ReadAsync(id)).RowVersion, "test-admin");
        var order = await ReadAsync(id);
        Assert.Equal(RedemptionState.Released, order.Promotion!.State); Assert.Null(order.CompletedAtUtc);
        await Lifecycle.TransitionAsync(id, terminal, order.RowVersion, "test-admin");
        Assert.Equal(order.Promotion.ReleasedAtUtc, (await ReadAsync(id)).Promotion!.ReleasedAtUtc);
        Assert.Equal(195, (await ReadAsync(await ReserveAsync(student))).Total);
    }

    [Fact]
    public async Task FullMerchandiseRefund_RestoresOnce_DeliveryAndPartialDoNot()
    {
        var student = await StudentAsync();
        var id = await ReserveAsync(student);
        await CompleteAsync(id);
        var order = await ReadAsync(id);
        Assert.Equal(195, order.Total);
        Assert.Equal(195, order.CollectedAmount);
        Assert.Equal(RedemptionState.Consumed, order.Promotion!.State);
        var delivery = await Refunds.RequestAsync(new(id, Guid.NewGuid().ToString("N"), "Delivery only", 15, []), "test-admin");
        await ConfirmRefundAsync(id, delivery);
        Assert.Equal(RedemptionState.Consumed, (await ReadAsync(id)).Promotion!.State);
        var part = await Refunds.RequestAsync(new(id, Guid.NewGuid().ToString("N"), "Partial merchandise", 0, [new(order.OrderItems[0].Id, 100)]), "test-admin");
        await ConfirmRefundAsync(id, part);
        Assert.Equal(RedemptionState.Consumed, (await ReadAsync(id)).Promotion!.State);
        var request = new RefundRequest(id, Guid.NewGuid().ToString("N"), "Remaining merchandise", 0, [new(order.OrderItems[0].Id, 80)]);
        var full = await Refunds.RequestAsync(request, "test-admin");
        Assert.Equal(full, await Refunds.RequestAsync(request, "test-admin"));
        Assert.Equal(RedemptionState.Consumed, (await ReadAsync(id)).Promotion!.State); // pending is not paid
        await ConfirmRefundAsync(id, full);
        var restored = (await ReadAsync(id)).Promotion!;
        Assert.Equal(RedemptionState.Released, restored.State);
        Assert.NotNull(restored.ConsumedAtUtc);
        Assert.Equal("FullMerchandiseRefund", restored.ReleaseReason);
        await using var db = fixture.CreateContext();
        var confirmed = await db.Refunds.SingleAsync(x => x.Id == full);
        await Refunds.DecideAsync(id, full, true, confirmed.DisbursementReference, [], "test-admin");
        Assert.Equal(restored.ReleasedAtUtc, (await ReadAsync(id)).Promotion!.ReleasedAtUtc);
        await Assert.ThrowsAsync<CommerceRuleException>(() => Refunds.RequestAsync(new(id, Guid.NewGuid().ToString("N"), "Over refund", 0, [new(order.OrderItems[0].Id, .01m)]), "test-admin"));
        Assert.Equal(195, (await ReadAsync(id)).Total); // original invoice is immutable
    }

    [Fact]
    public async Task ConcurrentRefunds_ReserveNoMoreThanOriginalNetLineBalance()
    {
        var user = await fixture.AddUserAsync();
        var id = await ReserveAsync(user.Id);
        await CompleteAsync(id);
        var order = await ReadAsync(id);
        async Task<bool> Request()
        {
            try { await Refunds.RequestAsync(new(id, Guid.NewGuid().ToString("N"), "Race", 0, [new(order.OrderItems[0].Id, 150)]), "test-admin"); return true; }
            catch (CommerceRuleException) { return false; }
        }
        var results = await Task.WhenAll(Request(), Request());
        Assert.Single(results, x => x);
    }

    [Fact]
    public async Task Coupon_ReplacesStudent_RefundRetainsUse_CancelReleases()
    {
        var student = await StudentAsync();
        var code = "TEST-" + Guid.NewGuid().ToString("N");
        await using (var db = fixture.CreateContext())
        {
            db.Promotions.Add(new Promotion { Kind = PromotionKind.Coupon, Code = code, Name = "Test coupon", DiscountKind = DiscountKind.Fixed, Value = 25, GlobalLimit = 2, PerCustomerLimit = 2, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var completed = await ReserveAsync(student, code);
        await CompleteAsync(completed);
        var order = await ReadAsync(completed);
        Assert.Equal(190, order.Total);
        Assert.Equal(PromotionKind.Coupon, order.Promotion!.Kind);
        var refund = await Refunds.RequestAsync(new(completed, Guid.NewGuid().ToString("N"), "Full", 0, [new(order.OrderItems[0].Id, 175)]), "test-admin");
        await ConfirmRefundAsync(completed, refund);
        Assert.Equal(RedemptionState.Consumed, (await ReadAsync(completed)).Promotion!.State);
        var canceled = await ReserveAsync(student, code);
        await Lifecycle.TransitionAsync(canceled, OrderStatus.Canceled, (await ReadAsync(canceled)).RowVersion, "test-admin");
        Assert.Equal(RedemptionState.Released, (await ReadAsync(canceled)).Promotion!.State);
        await ReserveAsync(student, code);
        await Assert.ThrowsAsync<CommerceRuleException>(() => ReserveAsync(student, code));
    }

    [Fact]
    public async Task LastCouponSlot_HasOneWinnerAcrossAccounts()
    {
        var code = "LAST-" + Guid.NewGuid().ToString("N");
        await using (var db = fixture.CreateContext())
        {
            db.Promotions.Add(new Promotion { Kind = PromotionKind.Coupon, Code = code, Name = "Last slot", DiscountKind = DiscountKind.Percentage, Value = 10, GlobalLimit = 1, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var users = new List<string>();
        for (var i = 0; i < 5; i++) users.Add((await fixture.AddUserAsync()).Id);
        async Task<bool> TryReserve(string user)
        {
            try { await ReserveAsync(user, code); return true; }
            catch (CommerceRuleException) { return false; }
        }
        Assert.Single(await Task.WhenAll(users.Select(TryReserve)), x => x);
    }

    [Fact]
    public async Task Checkout_RetryIsIdempotent_PersistedSnapshotAndNotificationsReconcile()
    {
        var student = await StudentAsync();
        await using (var db = fixture.CreateContext())
        {
            var product = new Product { Name = "Checkout", Price = 200, CategoryId = 1 };
            var cart = new Cart { UserId = student };
            db.AddRange(product, cart);
            await db.SaveChangesAsync();
            db.DbCartItems.Add(new DbCartItem { CartId = cart.Id, ProductId = product.Id, Quantity = 1, UnitPriceSnapshot = 200 });
            await db.SaveChangesAsync();
        }
        var input = new CheckoutViewModel { Name = "Test", Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Test", Building = "1", IdempotencyKey = Guid.NewGuid().ToString("N"), ReviewedTotal = 195, ReviewedPromotionId = 1 };
        var checkout = new CheckoutService(Transactions, new ProductPricingService(), Promotions, TimeProvider.System);
        var results = await Task.WhenAll(checkout.PlaceAsync(student, input), checkout.PlaceAsync(student, input));
        Assert.NotNull(results[0].OrderId);
        Assert.Equal(results[0].OrderId, results[1].OrderId);
        await using var read = fixture.CreateContext();
        var order = await ReadAsync(results[0].OrderId!.Value);
        Assert.Equal(20, order.OrderItems.Sum(x => x.DiscountAmount));
        Assert.Equal(1, order.OrderItems[0].CategoryIdSnapshot);
        Assert.Equal(2, await read.Notifications.CountAsync(x => x.OrderId == order.Id));
        Assert.Equal(1, await read.OrderPromotions.CountAsync(x => x.OrderId == order.Id));
        Assert.False(await read.DbCartItems.AnyAsync(x => x.Cart.UserId == student));
    }
}
