using System.ComponentModel.DataAnnotations;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class ProductWeightTierService(CommerceTransactionRunner transactions)
{
    public Task<int?> DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        transactions.ExecuteAsync<int?>(async context =>
        {
            var productId = await context.ProductWeightTiers.Where(t => t.Id == id).Select(t => (int?)t.ProductId).SingleOrDefaultAsync(cancellationToken);
            if (productId == null) return null;
            var product = await context.Products.FromSqlInterpolated($"SELECT * FROM [Products] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {productId}").SingleAsync(cancellationToken);
            var tier = await context.ProductWeightTiers.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
            if (tier != null) context.ProductWeightTiers.Remove(tier);
            context.Entry(product).Property(p => p.Name).IsModified = true;
            return productId;
        }, cancellationToken);

    public Task<int> SaveAsync(ProductWeightTier input, bool creating, CancellationToken cancellationToken = default) =>
        transactions.ExecuteAsync(async context =>
        {
            // Serializing on the parent also covers different overlapping tier ranges.
            var product = await context.Products
                .FromSqlInterpolated($"SELECT * FROM [Products] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {input.ProductId}")
                .SingleOrDefaultAsync(cancellationToken);
            if (product == null || product.SellingMode != SellingMode.ByWeight)
                throw new CommerceRuleException("المنتج غير موجود أو لا يباع بالوزن.");
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(input, new ValidationContext(input), errors, true) ||
                !Money.HasSupportedPrecision(input.FromKg) || !Money.HasSupportedPrecision(input.ToKg) ||
                !Money.HasSupportedPrecision(input.PricePerKg) || input.FromKg >= input.ToKg ||
                input.FromKg < product.MinKg || input.ToKg > product.MaxKg)
                throw new CommerceRuleException("راجع نطاق الوزن والسعر. الحد الأقصى منزلتان عشريتان.");
            if (await context.ProductWeightTiers.AnyAsync(t => t.ProductId == input.ProductId &&
                    (creating || t.Id != input.Id) && t.FromKg < input.ToKg && input.FromKg < t.ToKg, cancellationToken))
                throw new CommerceRuleException("تتداخل شريحة السعر مع شريحة موجودة.");

            ProductWeightTier tier;
            if (creating)
            {
                tier = new ProductWeightTier { ProductId = input.ProductId };
                context.ProductWeightTiers.Add(tier);
            }
            else
            {
                tier = await context.ProductWeightTiers.SingleOrDefaultAsync(t => t.Id == input.Id && t.ProductId == input.ProductId, cancellationToken)
                    ?? throw new CommerceRuleException("شريحة السعر غير موجودة.");
                if (input.RowVersion.Length == 0) throw new CommerceRuleException("أعد تحميل شريحة السعر وحاول مرة أخرى.");
                context.Entry(tier).Property(t => t.RowVersion).OriginalValue = input.RowVersion;
            }
            tier.FromKg = input.FromKg;
            tier.ToKg = input.ToKg;
            tier.PricePerKg = input.PricePerKg;
            // Changes invalidate a concurrent edit of the product's weight configuration.
            context.Entry(product).Property(p => p.Name).IsModified = true;
            await context.SaveChangesAsync(cancellationToken);
            return tier.Id;
        }, cancellationToken);
}
