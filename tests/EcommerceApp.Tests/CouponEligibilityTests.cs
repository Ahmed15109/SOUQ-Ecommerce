using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class CouponEligibilityTests(SqlServerFixture fixture)
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public DateTimeOffset Now = now; public override DateTimeOffset GetUtcNow() => Now; }

    [Fact]
    public async Task CouponBoundaries_MinimumCapScheduleAudienceAndDisabledCode()
    {
        var user = await fixture.AddUserAsync();
        var clock = new Clock(new DateTimeOffset(2031, 1, 5, 12, 0, 0, TimeSpan.Zero));
        var pricing = new PromotionService(clock);
        await using var db = fixture.CreateContext();
        var coupon = new Promotion { Kind = PromotionKind.Coupon, Code = "BOUND-" + Guid.NewGuid().ToString("N"), Name = "Boundaries", DiscountKind = DiscountKind.Percentage, Value = 25, MinimumSubtotal = 200, MaximumDiscount = 30,
            StartsAtUtc = clock.Now.UtcDateTime, EndsAtUtc = clock.Now.AddDays(1).UtcDateTime, Audience = PromotionAudience.SpecificCustomers, CreatedAtUtc = DateTime.UtcNow,
            Customers = [new PromotionCustomer { UserId = user.Id }] };
        db.Promotions.Add(coupon); await db.SaveChangesAsync();
        var quote = await pricing.QuoteAsync(db, user.Id, [100m, 100m], coupon.Code, false);
        Assert.Equal(30, quote.Discount); Assert.Equal(185, quote.Total); Assert.Equal(30, quote.Allocations.Sum());
        var belowMinimum = await pricing.TryQuoteAsync(db, user.Id, [199.99m], coupon.Code, false);
        Assert.False(belowMinimum.Succeeded);
        Assert.Null(belowMinimum.Quote);
        Assert.Contains("200.00", belowMinimum.Error);
        await Assert.ThrowsAsync<CommerceRuleException>(() => pricing.QuoteAsync(db, user.Id, [199.99m], coupon.Code, false));
        var outsider = await fixture.AddUserAsync();
        await Assert.ThrowsAsync<CommerceRuleException>(() => pricing.QuoteAsync(db, outsider.Id, [200m], coupon.Code, false));
        clock.Now = clock.Now.AddTicks(-1);
        await Assert.ThrowsAsync<CommerceRuleException>(() => pricing.QuoteAsync(db, user.Id, [200m], coupon.Code, false));
        clock.Now = clock.Now.AddDays(1).AddTicks(1);
        await Assert.ThrowsAsync<CommerceRuleException>(() => pricing.QuoteAsync(db, user.Id, [200m], coupon.Code, false));
        clock.Now = clock.Now.AddHours(-1); coupon.Enabled = false; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<CommerceRuleException>(() => pricing.QuoteAsync(db, user.Id, [200m], coupon.Code, false));
        db.Promotions.Add(new Promotion { Kind = PromotionKind.Coupon, Code = coupon.Code, Name = "Recycled", Value = 10, CreatedAtUtc = DateTime.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task FixedCoupon_IsCappedAtProductsSubtotal_AndDeliveryStaysSeparate()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var coupon = new Promotion
        {
            Kind = PromotionKind.Coupon,
            Code = "CAP-" + Guid.NewGuid().ToString("N"),
            Name = "Subtotal cap",
            DiscountKind = DiscountKind.Fixed,
            Value = 200,
            Enabled = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Promotions.Add(coupon);
        await db.SaveChangesAsync();

        var pricing = new PromotionService(TimeProvider.System);
        var equalToSubtotal = await pricing.QuoteAsync(db, user.Id, [200m], coupon.Code, false);
        Assert.Equal(200, equalToSubtotal.Subtotal);
        Assert.Equal(200, equalToSubtotal.Discount);
        Assert.Equal(15, equalToSubtotal.Delivery);
        Assert.Equal(15, equalToSubtotal.Total);

        coupon.Value = 250;
        await db.SaveChangesAsync();
        var greaterThanSubtotal = await pricing.QuoteAsync(db, user.Id, [200m], coupon.Code, false);
        Assert.Equal(200, greaterThanSubtotal.Discount);
        Assert.Equal(15, greaterThanSubtotal.Delivery);
        Assert.Equal(15, greaterThanSubtotal.Total);
    }
}
