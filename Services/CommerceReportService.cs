using EcommerceApp.Data;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class CommerceReportService(AppDbContext db, TimeProvider clock)
{
    public (DateOnly From, DateOnly Through) Range(string? period, DateOnly? from, DateOnly? through)
    {
        var today = DateOnly.FromDateTime(CairoCalendar.FromUtc(clock.GetUtcNow().UtcDateTime));
        var range = period switch
        {
            "week" => (today.AddDays(-((int)today.DayOfWeek + 6) % 7), today),
            "month" => (new DateOnly(today.Year, today.Month, 1), today),
            "year" => (new DateOnly(today.Year, 1, 1), today),
            "custom" when from.HasValue && through.HasValue => (from.Value, through.Value),
            "custom" => throw new CommerceRuleException("حدد تاريخ بداية ونهاية الفترة."),
            _ => (today, today)
        };
        if (range.Item2 < range.Item1 || range.Item2.DayNumber - range.Item1.DayNumber > 366 || range.Item1.Year < 2000 || range.Item2.Year > 2100)
            throw new CommerceRuleException("اختر فترة صالحة لا تتجاوز 367 يومًا.");
        return range;
    }

    public async Task<CommerceReport> GetAsync(DateOnly from, DateOnly through, CancellationToken ct = default, bool includeBreakdowns = true)
    {
        var start = CairoCalendar.StartOfDate(from);
        var end = CairoCalendar.StartOfDate(through.AddDays(1));
        var completed = db.Orders.AsNoTracking().Where(x => x.CompletedAtUtc >= start && x.CompletedAtUtc < end);
        var refunds = db.Refunds.AsNoTracking().Where(x => x.State == RefundState.Completed && x.CompletedAtUtc >= start && x.CompletedAtUtc < end);
        var lines = db.OrderItems.AsNoTracking().Where(x => x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end);
        var refundLines = db.RefundItems.AsNoTracking().Where(x => x.Refund.State == RefundState.Completed && x.Refund.CompletedAtUtc >= start && x.Refund.CompletedAtUtc < end);
        var result = new CommerceReport
        {
            From = from, Through = through,
            OrdersPlaced = await db.Orders.CountAsync(x => x.CreatedAt >= start && x.CreatedAt < end, ct),
            CompletedOrders = await completed.CountAsync(ct),
            LegacyDeliveredWithoutCompletion = await db.Orders.CountAsync(x => x.PricingVersion == 0 && x.Status == OrderStatus.Delivered && x.CompletedAtUtc == null, ct),
            GrossSales = await completed.SumAsync(x => x.Subtotal, ct), Discounts = await completed.SumAsync(x => x.DiscountTotal, ct),
            MerchandiseRefunds = await refunds.SumAsync(x => x.MerchandiseAmount, ct),
            DeliveryCollected = await completed.SumAsync(x => x.DeliveryFee, ct), DeliveryRefunded = await refunds.SumAsync(x => x.DeliveryAmount, ct),

        };
        if (!includeBreakdowns) return result;
        result.NewRegistrations = await db.Users.CountAsync(x => x.CreatedAtUtc >= start && x.CreatedAtUtc < end, ct);
        result.PurchasingCustomers = await completed.Where(x => x.UserId != null).Select(x => x.UserId).Distinct().CountAsync(ct);
        result.FirstPurchasers = await completed.Where(x => x.UserId != null && !db.Orders.Any(previous => previous.UserId == x.UserId &&
                (previous.CompletedAtUtc < start || (previous.Status == OrderStatus.Delivered && previous.CompletedAtUtc == null)))).Select(x => x.UserId).Distinct().CountAsync(ct);
        result.PurchasersWithUnknownHistory = await completed.Where(x => x.UserId != null && !db.Orders.Any(previous => previous.UserId == x.UserId && previous.CompletedAtUtc < start) &&
                db.Orders.Any(previous => previous.UserId == x.UserId && previous.Status == OrderStatus.Delivered && previous.CompletedAtUtc == null)).Select(x => x.UserId).Distinct().CountAsync(ct);
        result.ReturningPurchasers = await completed.Where(x => x.UserId != null && db.Orders.Any(previous => previous.UserId == x.UserId && previous.CompletedAtUtc < start)).Select(x => x.UserId).Distinct().CountAsync(ct);
        result.PharmacyRequests = await db.PharmacyRequests.CountAsync(x => x.CreatedAt >= start && x.CreatedAt < end, ct);
        result.VerifiedStudents = await db.StudentIdentities.CountAsync(x => x.IsVerified, ct);
        result.PendingStudents = await db.StudentApplications.CountAsync(x => x.State == VerificationState.Pending, ct);
        result.RejectedApplications = await db.StudentApplications.CountAsync(x => x.State == VerificationState.Rejected, ct);
        result.ExhaustedStudents = await db.StudentIdentities.CountAsync(s => s.IsVerified && db.OrderPromotions.Count(x => x.StudentIdentityId == s.Id && x.Kind == PromotionKind.Student && x.State != RedemptionState.Released) >= 10, ct);
        result.StudentOrders = await completed.CountAsync(x => x.StudentIdentityId != null, ct);
        result.ActiveStudents = await completed.Where(x => x.StudentIdentityId != null).Select(x => x.StudentIdentityId).Distinct().CountAsync(ct);
        result.RepeatStudents = await completed.Where(x => x.StudentIdentityId != null && db.Orders.Count(o => o.StudentIdentityId == x.StudentIdentityId && o.CompletedAtUtc < end && o.CompletedAtUtc != null) > 1).Select(x => x.StudentIdentityId).Distinct().CountAsync(ct);
        result.StudentSales = await completed.Where(x => x.StudentIdentityId != null).SumAsync(x => x.Subtotal - x.DiscountTotal, ct);
        result.StudentDiscounts = await completed.Where(x => x.Promotion != null && x.Promotion.Kind == PromotionKind.Student).SumAsync(x => x.DiscountTotal, ct);
        result.StudentReserved = await db.OrderPromotions.CountAsync(x => x.Kind == PromotionKind.Student && x.State == RedemptionState.Reserved, ct);
        result.StudentConsumed = await db.OrderPromotions.CountAsync(x => x.Kind == PromotionKind.Student && x.State == RedemptionState.Consumed, ct);
        result.StudentRemaining = await db.StudentIdentities.Where(s => s.IsVerified)
                .Select(s => db.OrderPromotions.Count(x => x.StudentIdentityId == s.Id && x.Kind == PromotionKind.Student && x.State != RedemptionState.Released))
                .SumAsync(used => used >= 10 ? 0 : 10 - used, ct);
        result.Units = await lines.Where(x => x.SelectedWeightKg == null).SumAsync(x => x.Quantity, ct);
        result.Kilograms = await lines.Where(x => x.SelectedWeightKg != null).SumAsync(x => x.Quantity * x.SelectedWeightKg!.Value, ct);
        var departments = await lines.GroupBy(x => new { x.CategoryIdSnapshot, x.CategoryNameSnapshot }).Select(g => new DepartmentPerformance
        {
            CategoryId = g.Key.CategoryIdSnapshot, Name = g.Key.CategoryNameSnapshot ?? "Unknown / Legacy", Orders = g.Select(x => x.OrderId).Distinct().Count(),
            Gross = g.Sum(x => x.LineTotal), Discount = g.Sum(x => x.DiscountAmount),
            Units = g.Sum(x => x.SelectedWeightKg == null ? x.Quantity : 0), Kilograms = g.Sum(x => x.SelectedWeightKg == null ? 0m : x.SelectedWeightKg.Value * x.Quantity)
        }).ToListAsync(ct);
        var departmentRefunds = await refundLines.GroupBy(x => new { x.OrderItem.CategoryIdSnapshot, x.OrderItem.CategoryNameSnapshot })
            .Select(g => new { g.Key.CategoryIdSnapshot, Name = g.Key.CategoryNameSnapshot ?? "Unknown / Legacy", Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        foreach (var refund in departmentRefunds)
        {
            var row = departments.SingleOrDefault(x => x.CategoryId == refund.CategoryIdSnapshot && x.Name == refund.Name);
            if (row == null) { row = new DepartmentPerformance { CategoryId = refund.CategoryIdSnapshot, Name = refund.Name }; departments.Add(row); }
            row.Refunds = refund.Amount;
        }
        result.Departments = departments.OrderByDescending(x => x.Net).ToList();
        result.Coupons = await db.Promotions.AsNoTracking().Where(x => x.Kind == PromotionKind.Coupon).OrderByDescending(x => x.Id).Take(100).Select(p => new CouponPerformance
        {
            Id = p.Id, Code = p.Code!, Enabled = p.Enabled, Capacity = p.GlobalLimit,
            Reserved = db.OrderPromotions.Count(x => x.PromotionId == p.Id && x.State == RedemptionState.Reserved),
            Consumed = db.OrderPromotions.Count(x => x.PromotionId == p.Id && x.State == RedemptionState.Consumed),
            Orders = db.OrderPromotions.Count(x => x.PromotionId == p.Id && x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end),
            Sales = db.OrderPromotions.Where(x => x.PromotionId == p.Id && x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end).Sum(x => x.Order.Subtotal - x.Order.DiscountTotal),
            Discounts = db.OrderPromotions.Where(x => x.PromotionId == p.Id && x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end).Sum(x => x.DiscountAmount)
        }).ToListAsync(ct);
        return result;
    }

    public Task<PagedResult<CustomerPerformance>> CustomersAsync(int page, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        return db.Users.AsNoTracking().OrderBy(x => x.Id).Select(u => new CustomerPerformance
        {
            Id = u.Id, Name = u.FullName, Email = u.Email, Phone = u.PhoneNumber, RegisteredAtUtc = u.CreatedAtUtc,
            Disabled = u.LockoutEnd > now, Orders = u.Orders.Count, Completed = u.Orders.Count(x => x.CompletedAtUtc != null),
            Collected = u.Orders.Where(x => x.PaidAtUtc != null).Sum(x => x.CollectedAmount ?? 0),
            MerchandiseSales = u.Orders.Where(x => x.CompletedAtUtc != null).Sum(x => x.Subtotal - x.DiscountTotal),
            Refunded = db.Refunds.Where(x => x.Order.UserId == u.Id && x.State == RefundState.Completed).Sum(x => x.MerchandiseAmount + x.DeliveryAmount),
            LastOrderUtc = u.Orders.Max(x => (DateTime?)x.CreatedAt), Student = db.StudentIdentities.Any(x => x.CurrentUserId == u.Id && x.IsVerified),
            Promotions = db.OrderPromotions.Count(x => x.Order.UserId == u.Id && x.State == RedemptionState.Consumed)
        }).ToPagedListAsync(page, 30, cancellationToken: ct);
    }

    public Task<PagedResult<ProductPerformance>> ProductsAsync(DateOnly from, DateOnly through, int page, CancellationToken ct = default)
    {
        var start = CairoCalendar.StartOfDate(from); var end = CairoCalendar.StartOfDate(through.AddDays(1));
        // Select historical keys that have a sale OR a refund in the range, so refund-only periods remain visible.
        var source = db.OrderItems.AsNoTracking().Where(x => (x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end) ||
            db.RefundItems.Any(r => r.OrderItemId == x.Id && r.Refund.State == RefundState.Completed && r.Refund.CompletedAtUtc >= start && r.Refund.CompletedAtUtc < end));
        return source.GroupBy(x => new { x.ProductId, x.ProductName, x.CategoryNameSnapshot }).Select(g => new ProductPerformance
        {
            ProductId = g.Key.ProductId, Name = g.Key.ProductName, Category = g.Key.CategoryNameSnapshot ?? "Unknown / Legacy",
            Orders = g.Where(x => x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end).Select(x => x.OrderId).Distinct().Count(),
            Gross = g.Sum(x => x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end ? x.LineTotal : 0),
            Discount = g.Sum(x => x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end ? x.DiscountAmount : 0),
            Units = g.Sum(x => x.SelectedWeightKg == null && x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end ? x.Quantity : 0),
            Kilograms = g.Sum(x => x.SelectedWeightKg != null && x.Order.CompletedAtUtc >= start && x.Order.CompletedAtUtc < end ? x.Quantity * x.SelectedWeightKg.Value : 0),
            Refunds = db.RefundItems.Where(r => r.OrderItem.ProductId == g.Key.ProductId && r.OrderItem.ProductName == g.Key.ProductName && r.OrderItem.CategoryNameSnapshot == g.Key.CategoryNameSnapshot &&
                r.Refund.State == RefundState.Completed && r.Refund.CompletedAtUtc >= start && r.Refund.CompletedAtUtc < end).Sum(r => r.Amount)
        }).OrderBy(x => x.ProductId).ThenBy(x => x.Name).ThenBy(x => x.Category).ToPagedListAsync(page, 30, cancellationToken: ct);
    }
}
