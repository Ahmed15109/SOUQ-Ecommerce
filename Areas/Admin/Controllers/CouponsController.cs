using System.Security.Claims;
using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Policy = AppPermissions.ManageStoreContent), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CouponsController(AppDbContext db, CouponManagementService coupons, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(int page = 1)
    {
        ViewData["NowUtc"] = clock.GetUtcNow().UtcDateTime;
        return View(await db.Promotions.AsNoTracking().Where(x => x.Kind == PromotionKind.Coupon)
            .OrderByDescending(x => x.Id).Select(p => new CouponListItem
            {
                Coupon = p,
                Reserved = db.OrderPromotions.Count(x => x.PromotionId == p.Id && x.State == RedemptionState.Reserved),
                Consumed = db.OrderPromotions.Count(x => x.PromotionId == p.Id && x.State == RedemptionState.Consumed)
            }).ToPagedListAsync(page, 20, cancellationToken: HttpContext.RequestAborted));
    }
    public async Task<IActionResult> Usage(int id, int page = 1)
    {
        var coupon = await db.Promotions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Kind == PromotionKind.Coupon);
        if (coupon == null) return NotFound();
        ViewData["CouponId"] = id; ViewData["Code"] = coupon.Code;
        var query = db.OrderPromotions.AsNoTracking().Where(x => x.PromotionId == id).GroupBy(x => x.CustomerKey)
            .Select(g => new CouponCustomerUsage
            {
                CustomerKey = g.Key, Reserved = g.Count(x => x.State == RedemptionState.Reserved),
                Consumed = g.Count(x => x.State == RedemptionState.Consumed), Released = g.Count(x => x.State == RedemptionState.Released),
                CompletedOrders = g.Count(x => x.Order.CompletedAtUtc != null),
                MerchandiseSales = g.Sum(x => x.Order.CompletedAtUtc != null ? x.Order.Subtotal - x.Order.DiscountTotal : 0),
                Discounts = g.Sum(x => x.Order.CompletedAtUtc != null ? x.DiscountAmount : 0)
            }).OrderBy(x => x.CustomerKey);
        return View(await query.ToPagedListAsync(page, 30));
    }
    public async Task<IActionResult> Edit(int id = 0)
    {
        if (id == 0) return View(new CouponInput());
        var coupon = await db.Promotions.AsNoTracking().Include(x => x.Customers).SingleOrDefaultAsync(x => x.Id == id && x.Kind == PromotionKind.Coupon);
        if (coupon == null) return NotFound();
        ViewData["Reserved"] = await db.OrderPromotions.CountAsync(x => x.PromotionId == id && x.State == RedemptionState.Reserved);
        ViewData["Consumed"] = await db.OrderPromotions.CountAsync(x => x.PromotionId == id && x.State == RedemptionState.Consumed);
        return View(new CouponInput
        {
            Id = id, Code = coupon.Code!, Name = coupon.Name, DiscountKind = coupon.DiscountKind, Value = coupon.Value,
            MinimumSubtotal = coupon.MinimumSubtotal, MaximumDiscount = coupon.MaximumDiscount, Enabled = coupon.Enabled,
            StartsAtCairo = coupon.StartsAtUtc.HasValue ? CairoCalendar.FromUtc(coupon.StartsAtUtc.Value) : null,
            EndsAtCairo = coupon.EndsAtUtc.HasValue ? CairoCalendar.FromUtc(coupon.EndsAtUtc.Value) : null,
            GlobalLimit = coupon.GlobalLimit, PerCustomerLimit = coupon.PerCustomerLimit, Audience = coupon.Audience,
            CustomerIds = string.Join(Environment.NewLine, coupon.Customers.Select(x => x.UserId)), RowVersion = coupon.RowVersion
        });
    }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CouponInput input)
    {
        if (ModelState.IsValid)
        {
            try { var id = await coupons.SaveAsync(input, User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); return RedirectToAction(nameof(Edit), new { id }); }
            catch (CommerceRuleException error) { ModelState.AddModelError("", error.Message); }
        }
        return View(input);
    }
}
