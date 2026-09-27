using EcommerceApp.Constants;
using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed record CartMutationResult(int Count, decimal CartTotal, decimal DeliveryFee, decimal FinalTotal, decimal ItemTotal);

public sealed class CartMutationService(CommerceTransactionRunner transactions, IProductPricingService pricing, TimeProvider clock)
{
    public Task<CartMutationResult> AddAsync(string userId, int productId, decimal? weight, bool cutting, Guid operationId, CancellationToken ct = default) =>
        MutateAsync(userId, operationId, async (db, cart) =>
        {
            var product = await db.Products.Include(x => x.WeightTiers).SingleOrDefaultAsync(x => x.Id == productId, ct)
                ?? throw new CommerceRuleException("المنتج غير موجود.");
            if (weight.HasValue && product.SellingMode != SellingMode.ByWeight)
                throw new CommerceRuleException("المنتج المحدد لا يباع بالوزن.");
            var price = pricing.Calculate(product, weight, cutting);
            if (!price.IsValid) throw new CommerceRuleException(price.ErrorMessage ?? "راجع اختيار المنتج.");
            var count = await db.DbCartItems.Where(x => x.CartId == cart.Id).SumAsync(x => x.Quantity, ct);
            if (count >= CommerceLimits.MaxTotalCartQuantity) throw new CommerceRuleException("تم بلوغ الحد الأقصى لعناصر السلة.");
            var item = await db.DbCartItems.SingleOrDefaultAsync(x => x.CartId == cart.Id && x.ProductId == productId && x.SelectedWeightKg == price.SelectedWeightKg && x.CuttingSelected == price.CuttingSelected, ct);
            if (item?.Quantity >= CommerceLimits.MaxQuantityPerLine) throw new CommerceRuleException("تم بلوغ الحد الأقصى لكمية المنتج.");
            if (item == null)
            {
                item = new DbCartItem { CartId = cart.Id, ProductId = productId, Quantity = 0, SelectedWeightKg = price.SelectedWeightKg, CuttingSelected = price.CuttingSelected };
                db.DbCartItems.Add(item);
            }
            item.Quantity++;
            item.UnitPriceSnapshot = price.UnitPrice; item.SelectedPricePerKg = price.SelectedPricePerKg;
            item.CuttingFeeApplied = price.CuttingFeeApplied; item.ProductNameSnapshot = product.Name; item.ImageUrlSnapshot = product.ImageUrl;
            return item.UnitPriceSnapshot * item.Quantity;
        }, ct);

    public Task<CartMutationResult> QuantityAsync(string userId, int itemId, int quantity, Guid operationId, CancellationToken ct = default) =>
        MutateAsync(userId, operationId, async (db, cart) =>
        {
            if (quantity > CommerceLimits.MaxQuantityPerLine) throw new CommerceRuleException("الكمية تتجاوز الحد الأقصى.");
            var item = await db.DbCartItems.SingleOrDefaultAsync(x => x.Id == itemId && x.CartId == cart.Id, ct)
                ?? throw new CommerceRuleException("عنصر السلة غير موجود.");
            if (quantity <= 0) { db.DbCartItems.Remove(item); return 0m; }
            var others = await db.DbCartItems.Where(x => x.CartId == cart.Id && x.Id != itemId).SumAsync(x => x.Quantity, ct);
            if (others + quantity > CommerceLimits.MaxTotalCartQuantity) throw new CommerceRuleException("تم بلوغ الحد الأقصى لعناصر السلة.");
            item.Quantity = quantity;
            return item.UnitPriceSnapshot * quantity;
        }, ct, itemId);

    private Task<CartMutationResult> MutateAsync(string userId, Guid operationId, Func<AppDbContext, Cart, Task<decimal>> operation, CancellationToken ct, int? resultItemId = null)
    {
        if (operationId == Guid.Empty) throw new CommerceRuleException("رمز العملية غير صحيح.");
        return transactions.ExecuteAsync(async db =>
        {
            var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync(ct);
            if (user == null || user.LockoutEnd > clock.GetUtcNow()) throw new CommerceRuleException("الحساب غير متاح.");
            var cart = await db.Carts.SingleOrDefaultAsync(x => x.UserId == userId, ct);
            if (cart == null) { cart = new Cart { UserId = userId, CreatedAt = clock.GetUtcNow().UtcDateTime }; db.Carts.Add(cart); await db.SaveChangesAsync(ct); }
            var key = PromotionService.CustomerKey(userId);
            var receipt = await db.CartMutations.SingleOrDefaultAsync(x => x.Id == operationId, ct);
            var itemTotal = 0m;
            if (receipt == null)
            {
                itemTotal = await operation(db, cart);
                db.CartMutations.Add(new CartMutation { Id = operationId, CustomerKey = key, CreatedAtUtc = clock.GetUtcNow().UtcDateTime });
                await db.SaveChangesAsync(ct);
            }
            else if (receipt.CustomerKey != key) throw new CommerceRuleException("رمز العملية غير صحيح.");
            var lines = await db.DbCartItems.AsNoTracking().Where(x => x.CartId == cart.Id).ToListAsync(ct);
            if (receipt != null && resultItemId.HasValue)
                itemTotal = lines.Where(x => x.Id == resultItemId.Value).Sum(x => x.UnitPriceSnapshot * x.Quantity);
            var total = lines.Sum(x => x.UnitPriceSnapshot * x.Quantity);
            return new CartMutationResult(lines.Sum(x => x.Quantity), total, PromotionService.DeliveryFee, total + PromotionService.DeliveryFee, itemTotal);
        }, ct);
    }
}
