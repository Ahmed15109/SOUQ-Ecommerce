using System.ComponentModel.DataAnnotations;
using EcommerceApp.Constants;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed record CheckoutResult(int? OrderId, string? ReviewMessage, bool CouponError = false);

public sealed class CheckoutService(CommerceTransactionRunner transactions, IProductPricingService pricing,
    PromotionService promotions, TimeProvider clock)
{
    public Task<CheckoutResult> PlaceAsync(string userId, CheckoutViewModel input, CancellationToken ct = default)
    {
        var validation = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), validation, true))
            throw new CommerceRuleException("راجع بيانات الشحن ورمز تأكيد الطلب.");
        return transactions.ExecuteAsync(async db =>
        {
            // Serializes same-account checkout and identity binding. No network or file IO in this transaction.
            var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync(ct);
            if (user == null || user.LockoutEnd > clock.GetUtcNow()) throw new CommerceRuleException("الحساب غير متاح.");
            var existing = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId && x.IdempotencyKey == input.IdempotencyKey, ct);
            if (existing != null) return new CheckoutResult(existing.Id, null);
            var cart = await db.Carts.SingleOrDefaultAsync(x => x.UserId == userId, ct);
            var cartItems = cart == null ? [] : await db.DbCartItems.Where(x => x.CartId == cart.Id).OrderBy(x => x.Id).ToListAsync(ct);
            if (cartItems.Count == 0) throw new CommerceRuleException("سلة التسوق فارغة.");
            if (cartItems.Any(x => x.Quantity < 1 || x.Quantity > CommerceLimits.MaxQuantityPerLine) || cartItems.Sum(x => x.Quantity) > CommerceLimits.MaxTotalCartQuantity)
                throw new CommerceRuleException("كمية المنتجات تتجاوز الحد المسموح.");
            var productIds = cartItems.Select(x => x.ProductId).Distinct().ToList();
            var products = await db.Products.Include(x => x.WeightTiers).Include(x => x.Category)
                .Where(x => productIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var items = new List<OrderItem>();
            var pricesChanged = false;
            foreach (var item in cartItems)
            {
                if (!products.TryGetValue(item.ProductId, out var product)) throw new CommerceRuleException("أحد المنتجات لم يعد متاحًا. راجع السلة.");
                var price = pricing.Calculate(product, item.SelectedWeightKg, item.CuttingSelected);
                if (!price.IsValid) throw new CommerceRuleException($"{product.Name}: {price.ErrorMessage}");
                if (item.UnitPriceSnapshot != price.UnitPrice || item.SelectedPricePerKg != price.SelectedPricePerKg || item.CuttingFeeApplied != price.CuttingFeeApplied)
                    pricesChanged = true;
                item.UnitPriceSnapshot = price.UnitPrice;
                item.SelectedPricePerKg = price.SelectedPricePerKg;
                item.CuttingSelected = price.CuttingSelected;
                item.CuttingFeeApplied = price.CuttingFeeApplied;
                item.ProductNameSnapshot = product.Name;
                item.ImageUrlSnapshot = product.ImageUrl;
                items.Add(new OrderItem
                {
                    ProductId = product.Id, ProductName = product.Name, ImageUrl = product.ImageUrl,
                    CategoryIdSnapshot = product.CategoryId, CategoryNameSnapshot = product.Category?.Name,
                    UnitPrice = price.UnitPrice, Quantity = item.Quantity, LineTotal = checked(price.UnitPrice * item.Quantity),
                    SelectedWeightKg = price.SelectedWeightKg, SelectedPricePerKg = price.SelectedPricePerKg,
                    CuttingSelected = price.CuttingSelected, CuttingFeeApplied = price.CuttingFeeApplied
                });
            }
            if (pricesChanged) return new CheckoutResult(null, "تم تحديث أسعار بعض المنتجات. راجع الإجمالي ثم أكد الطلب مرة أخرى.");
            var quoteResult = await promotions.TryQuoteAsync(db, userId, items.Select(x => x.LineTotal).ToList(), input.AppliedCouponCode, true, ct);
            if (!quoteResult.Succeeded) return new CheckoutResult(null, quoteResult.Error, true);
            var quote = quoteResult.Quote!;
            if (input.ReviewedTotal != quote.Total || input.ReviewedPromotionId != quote.Promotion?.Id)
                return new CheckoutResult(null, "تغير الخصم أو الإجمالي. راجع السعر الحالي وأكد الطلب مرة أخرى.");
            var order = new Order
            {
                UserId = userId, FullName = input.Name.Trim(), Phone = input.Phone.Trim(), City = input.City.Trim(),
                Area = input.Area.Trim(), Street = input.Street.Trim(), Building = input.Building.Trim(), Notes = input.Notes?.Trim() ?? "",
                CreatedAt = clock.GetUtcNow().UtcDateTime, IdempotencyKey = input.IdempotencyKey, OrderItems = items
            };
            promotions.Apply(order, quote, userId);
            db.Orders.Add(order);
            db.DbCartItems.RemoveRange(cartItems);
            await db.SaveChangesAsync(ct);
            // Persist the inbox entries in this same transaction. Other sessions see them only after commit.
            new NotificationService(db).AddOrderNotifications(order, userId);
            BusinessAudit.Add(db, clock, userId, "Order.Accepted", "Order", order.Id, $"PricingVersion={order.PricingVersion}");
            return new CheckoutResult(order.Id, null);
        }, ct);
    }
}
