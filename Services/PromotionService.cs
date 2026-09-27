using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed record OrderQuote(decimal Subtotal, decimal Discount, decimal Delivery, decimal Total,
    int? StudentIdentityId, Promotion? Promotion, IReadOnlyList<decimal> Allocations)
{
    public string PromotionLabel => Promotion?.Name ?? "بدون خصم";
}

public sealed record PromotionQuoteResult(OrderQuote? Quote, string? Error)
{
    public bool Succeeded => Quote != null;
}

public sealed class PromotionService(TimeProvider clock)
{
    public const int StudentAllowance = 10;
    public const decimal DeliveryFee = 15m;

    public static string CustomerKey(string userId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId)));

    public static string NormalizeCode(string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (!Regex.IsMatch(normalized, "^[A-Z0-9][A-Z0-9_-]{2,39}$", RegexOptions.CultureInvariant))
            throw new CommerceRuleException("رمز الكوبون غير صحيح.");
        return normalized;
    }

    // Call inside the accepting serializable transaction with lockCapacity=true.
    // Preview never reserves; the same evaluation is repeated when the order is accepted.
    public async Task<OrderQuote> QuoteAsync(AppDbContext db, string userId, IReadOnlyList<decimal> grossLines,
        string? coupon, bool lockCapacity, CancellationToken ct = default)
    {
        var result = await TryQuoteAsync(db, userId, grossLines, coupon, lockCapacity, ct);
        return result.Quote ?? throw new CommerceRuleException(result.Error ?? "تعذر حساب الخصم.");
    }

    public async Task<PromotionQuoteResult> TryQuoteAsync(AppDbContext db, string userId, IReadOnlyList<decimal> grossLines,
        string? coupon, bool lockCapacity, CancellationToken ct = default)
    {
        if (grossLines.Any(x => x < 0 || !Money.HasSupportedPrecision(x)))
            return Failure("تعذر حساب الأسعار. راجع السلة.");
        var subtotal = grossLines.Sum();
        var identity = lockCapacity
            ? await db.StudentIdentities.FromSqlInterpolated($"SELECT * FROM [StudentIdentities] WITH (UPDLOCK,HOLDLOCK) WHERE [CurrentUserId] = {userId}").SingleOrDefaultAsync(ct)
            : await db.StudentIdentities.AsNoTracking().SingleOrDefaultAsync(x => x.CurrentUserId == userId, ct);
        var verified = identity?.IsVerified == true;
        Promotion? promotion = null;
        var suppliedCoupon = !string.IsNullOrWhiteSpace(coupon);
        if (suppliedCoupon)
        {
            var code = coupon!.Trim().ToUpperInvariant();
            if (!Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9_-]{2,39}$", RegexOptions.CultureInvariant))
                return Failure("رمز الكوبون غير صحيح.");
            promotion = lockCapacity
                ? await db.Promotions.FromSqlInterpolated($"SELECT * FROM [Promotions] WITH (UPDLOCK,HOLDLOCK) WHERE [Code] = {code}").SingleOrDefaultAsync(ct)
                : await db.Promotions.AsNoTracking().SingleOrDefaultAsync(x => x.Code == code, ct);
            if (promotion?.Kind != PromotionKind.Coupon) return Failure("الكوبون غير متاح لهذا الطلب.");
        }
        else if (verified)
        {
            var uses = await db.OrderPromotions.CountAsync(x => x.StudentIdentityId == identity!.Id &&
                x.Kind == PromotionKind.Student && x.State != RedemptionState.Released, ct);
            if (uses < StudentAllowance)
                promotion = lockCapacity
                    ? await db.Promotions.FromSqlInterpolated($"SELECT * FROM [Promotions] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {Promotion.StudentPromotionId}").SingleAsync(ct)
                    : await db.Promotions.AsNoTracking().SingleAsync(x => x.Id == Promotion.StudentPromotionId, ct);
        }
        if (promotion != null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            string? ineligibleReason = null;
            if (!promotion.Enabled)
                ineligibleReason = "الكوبون غير مفعّل.";
            else if (promotion.StartsAtUtc.HasValue && promotion.StartsAtUtc > now)
                ineligibleReason = "لم يبدأ وقت استخدام الكوبون بعد.";
            else if (promotion.EndsAtUtc.HasValue && now >= promotion.EndsAtUtc)
                ineligibleReason = "انتهت صلاحية الكوبون.";
            else if (subtotal < promotion.MinimumSubtotal)
                ineligibleReason = $"الحد الأدنى لاستخدام الكوبون هو {promotion.MinimumSubtotal:N2} ج.م.";

            var audienceEligible = promotion.Audience switch
            {
                PromotionAudience.Everyone => true,
                PromotionAudience.VerifiedStudents => verified,
                PromotionAudience.SpecificCustomers => await db.PromotionCustomers.AnyAsync(x => x.PromotionId == promotion.Id && x.UserId == userId, ct),
                _ => false
            };
            if (ineligibleReason == null && !audienceEligible)
                ineligibleReason = "الكوبون لا ينطبق على هذا الحساب.";

            var redemptions = db.OrderPromotions.Where(x => x.PromotionId == promotion.Id && x.State != RedemptionState.Released);
            if (ineligibleReason == null && promotion.GlobalLimit.HasValue && await redemptions.CountAsync(ct) >= promotion.GlobalLimit)
                ineligibleReason = "نفد الحد المتاح لاستخدام الكوبون.";
            if (ineligibleReason == null && promotion.PerCustomerLimit.HasValue)
            {
                var customerKey = CustomerKey(userId);
                if (await redemptions.CountAsync(x => x.CustomerKey == customerKey, ct) >= promotion.PerCustomerLimit)
                    ineligibleReason = "تم استخدام الحد المسموح لهذا الكوبون على هذا الحساب.";
            }
            if (ineligibleReason != null)
            {
                if (suppliedCoupon) return Failure(ineligibleReason);
                promotion = null;
            }
        }
        var discount = promotion == null ? 0 : Math.Min(subtotal, Money.Round(
            promotion.DiscountKind == DiscountKind.Percentage ? subtotal * promotion.Value / 100m : promotion.Value));
        if (promotion?.MaximumDiscount is decimal cap) discount = Math.Min(discount, cap);
        if (discount == 0) promotion = null;
        return new PromotionQuoteResult(new OrderQuote(subtotal, discount, DeliveryFee, subtotal - discount + DeliveryFee,
            verified ? identity!.Id : null, promotion, Allocate(grossLines, discount)), null);
    }

    private static PromotionQuoteResult Failure(string message) => new(null, message);

    public static IReadOnlyList<decimal> Allocate(IReadOnlyList<decimal> grossLines, decimal discount)
    {
        var total = grossLines.Sum();
        if (discount < 0 || discount > total || !Money.HasSupportedPrecision(discount) || grossLines.Any(x => x < 0 || !Money.HasSupportedPrecision(x)))
            throw new ArgumentOutOfRangeException(nameof(discount));
        var amounts = new decimal[grossLines.Count];
        if (total == 0 || discount == 0) return amounts;
        // Floor proportional shares, then largest fractional remainder; stable line order breaks ties.
        var shares = grossLines.Select(x => discount * x / total).ToArray();
        for (var i = 0; i < amounts.Length; i++) amounts[i] = decimal.Floor(shares[i] * 100m) / 100m;
        var pennies = (int)((discount - amounts.Sum()) * 100m);
        foreach (var i in Enumerable.Range(0, amounts.Length).OrderByDescending(i => shares[i] - amounts[i]).ThenBy(i => i).Take(pennies))
            amounts[i] += .01m;
        return amounts;
    }

    public void Apply(Order order, OrderQuote quote, string userId)
    {
        order.PricingVersion = 1;
        order.Subtotal = quote.Subtotal;
        order.DiscountTotal = quote.Discount;
        order.DeliveryFee = quote.Delivery;
        order.Total = quote.Total;
        order.StudentIdentityId = quote.StudentIdentityId;
        for (var i = 0; i < order.OrderItems.Count; i++) order.OrderItems[i].DiscountAmount = quote.Allocations[i];
        if (quote.Promotion is not { } promotion) return;
        order.Promotion = new OrderPromotion
        {
            PromotionId = promotion.Id, CustomerKey = CustomerKey(userId),
            StudentIdentityId = promotion.Kind == PromotionKind.Student ? quote.StudentIdentityId : null,
            Kind = promotion.Kind, CodeSnapshot = promotion.Code, NameSnapshot = promotion.Name,
            DiscountKind = promotion.DiscountKind, ValueSnapshot = promotion.Value, DiscountAmount = quote.Discount,
            State = RedemptionState.Reserved, ReservedAtUtc = clock.GetUtcNow().UtcDateTime
        };
    }
}
