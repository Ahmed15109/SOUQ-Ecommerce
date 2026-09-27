using EcommerceApp.Data;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

// Read-only operational queries. All mutations remain in OrderLifecycleService / RefundService.
public sealed class AdminOrderQuery(AppDbContext db)
{
    public Task<Dictionary<OrderStatus, int>> StatusCountsAsync(CancellationToken ct = default) =>
        CountsAsync(db.Orders.AsNoTracking(), ct);

    private static Task<Dictionary<OrderStatus, int>> CountsAsync(IQueryable<Order> orders, CancellationToken ct) =>
        orders.GroupBy(x => x.Status).Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

    public async Task<AdminOrdersPage> GetAsync(AdminOrderFilter filter, CancellationToken ct = default)
    {
        if (filter.From?.Year is < 2000 or > 2100 || filter.Through?.Year is < 2000 or > 2100 || filter.From > filter.Through)
            throw new CommerceRuleException("اختر تاريخ بداية ونهاية صالحين بين عامي 2000 و2100.");
        var query = db.Orders.AsNoTracking().AsQueryable();
        if (filter.From is { } from)
        {
            var start = CairoCalendar.StartOfDate(from);
            query = query.Where(x => x.CreatedAt >= start);
        }
        if (filter.Through is { } through)
        {
            var end = CairoCalendar.StartOfDate(through.AddDays(1));
            query = query.Where(x => x.CreatedAt < end);
        }
        if (!string.IsNullOrWhiteSpace(filter.Customer))
        {
            var customer = filter.Customer.Trim();
            query = query.Where(x => x.FullName.Contains(customer) || x.Phone.Contains(customer));
        }
        if (filter.OrderNumber is { } number) query = query.Where(x => x.Id == number);
        query = filter.Collection switch
        {
            CollectionFilter.Collected => query.Where(x => x.PaidAtUtc != null),
            CollectionFilter.Unconfirmed => query.Where(x => x.PaidAtUtc == null),
            CollectionFilter.Completed => query.Where(x => x.CompletedAtUtc != null),
            _ => query
        };
        query = filter.Promotion switch
        {
            OrderPromotionFilter.Student => query.Where(x => x.StudentIdentityId != null),
            OrderPromotionFilter.Coupon => query.Where(x => x.Promotion != null && x.Promotion.Kind == PromotionKind.Coupon),
            OrderPromotionFilter.None => query.Where(x => x.Promotion == null),
            _ => query
        };
        if (filter.Refund is { } refund) query = query.Where(x => x.Refunds.Any(r => r.State == refund));
        // Counts reflect the other filters; choosing a status never hides the other status tabs.
        var counts = await CountsAsync(query, ct);
        if (filter.Status is { } status) query = query.Where(x => x.Status == status);
        var orders = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new AdminOrderRow
            {
                Id = x.Id, Customer = x.FullName, CreatedAt = x.CreatedAt, Status = x.Status,
                Total = x.Total, Discount = x.DiscountTotal, Delivery = x.DeliveryFee,
                Collected = x.PaidAtUtc != null, Completed = x.CompletedAtUtc != null, Legacy = x.PricingVersion == 0,
                Student = x.StudentIdentityId != null, Promotion = x.Promotion == null ? null : x.Promotion.Kind,
                Coupon = x.Promotion == null ? null : x.Promotion.CodeSnapshot
            }).ToPagedListAsync(filter.Page, filter.PageSize, maxPageSize: 100, cancellationToken: ct);
        return new(filter, orders, counts);
    }
}
