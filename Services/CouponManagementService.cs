using System.ComponentModel.DataAnnotations;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class CouponManagementService(CommerceTransactionRunner transactions, TimeProvider clock)
{
    public Task<int> SaveAsync(CouponInput input, string actor, CancellationToken ct = default)
    {
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), errors, true) || !Enum.IsDefined(input.DiscountKind) ||
            !Enum.IsDefined(input.Audience) || input.Value <= 0 || (input.DiscountKind == DiscountKind.Percentage && input.Value > 100) ||
            input.Value > 1000000 || input.MinimumSubtotal < 0 || input.MinimumSubtotal > 1000000000 || input.MaximumDiscount is <= 0 or > 1000000 ||
            new decimal?[] { input.Value, input.MinimumSubtotal, input.MaximumDiscount }.Any(x => x.HasValue && !Money.HasSupportedPrecision(x.Value)) ||
            input.GlobalLimit is <= 0 || input.PerCustomerLimit is <= 0)
            throw new CommerceRuleException("راجع قيمة الخصم والحدود والجمهور. النسبة لا تتجاوز 100%.");
        var code = PromotionService.NormalizeCode(input.Code);
        DateTime? start, end;
        try { start = input.StartsAtCairo.HasValue ? CairoCalendar.ToUtc(input.StartsAtCairo.Value) : null; end = input.EndsAtCairo.HasValue ? CairoCalendar.ToUtc(input.EndsAtCairo.Value) : null; }
        catch (ArgumentException error) { throw new CommerceRuleException(error.Message); }
        if (start.HasValue && end.HasValue && end <= start) throw new CommerceRuleException("انتهاء الكوبون يجب أن يكون بعد بدايته.");
        var customerIds = (input.CustomerIds ?? "").Split([',', '\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        if (customerIds.Count > 100 || (input.Audience == PromotionAudience.SpecificCustomers && customerIds.Count == 0))
            throw new CommerceRuleException("حدد من 1 إلى 100 معرف حساب للجمهور المحدد.");
        return transactions.ExecuteAsync(async db =>
        {
            if (input.Audience == PromotionAudience.SpecificCustomers && await db.Users.CountAsync(x => customerIds.Contains(x.Id), ct) != customerIds.Count)
                throw new CommerceRuleException("أحد معرفات العملاء غير موجود.");
            Promotion promotion;
            if (input.Id == 0)
            {
                if (await db.Promotions.AnyAsync(x => x.Code == code, ct)) throw new CommerceRuleException("تم استخدام هذا الرمز من قبل ولا يمكن إعادة استخدامه.");
                promotion = new Promotion { Kind = PromotionKind.Coupon, Code = code, CreatedAtUtc = clock.GetUtcNow().UtcDateTime };
                db.Promotions.Add(promotion);
            }
            else
            {
                promotion = await db.Promotions.FromSqlInterpolated($"SELECT * FROM [Promotions] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {input.Id}").SingleOrDefaultAsync(ct)
                    ?? throw new CommerceRuleException("الكوبون غير موجود.");
                if (promotion.Kind != PromotionKind.Coupon || promotion.Code != code) throw new CommerceRuleException("لا يمكن تغيير رمز الكوبون التاريخي.");
                if (input.RowVersion.Length == 0 || !input.RowVersion.SequenceEqual(promotion.RowVersion)) throw new CommerceRuleException("تم تعديل الكوبون. أعد تحميل الصفحة.");
                db.PromotionCustomers.RemoveRange(await db.PromotionCustomers.Where(x => x.PromotionId == input.Id).ToListAsync(ct));
                await db.SaveChangesAsync(ct);
            }
            promotion.Name = input.Name.Trim(); promotion.DiscountKind = input.DiscountKind; promotion.Value = input.Value;
            promotion.MinimumSubtotal = input.MinimumSubtotal; promotion.MaximumDiscount = input.MaximumDiscount;
            promotion.Enabled = input.Enabled; promotion.StartsAtUtc = start; promotion.EndsAtUtc = end;
            promotion.GlobalLimit = input.GlobalLimit; promotion.PerCustomerLimit = input.PerCustomerLimit; promotion.Audience = input.Audience;
            if (input.Audience == PromotionAudience.SpecificCustomers)
                promotion.Customers = customerIds.Select(x => new PromotionCustomer { UserId = x }).ToList();
            await db.SaveChangesAsync(ct);
            BusinessAudit.Add(db, clock, actor, input.Id == 0 ? "Coupon.Created" : "Coupon.Updated", "Promotion", promotion.Id,
                $"Enabled={promotion.Enabled};Kind={promotion.DiscountKind};Value={promotion.Value};GlobalLimit={promotion.GlobalLimit};PerCustomerLimit={promotion.PerCustomerLimit}");
            return promotion.Id;
        }, ct);
    }
}
