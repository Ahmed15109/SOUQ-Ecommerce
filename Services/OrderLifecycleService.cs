using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class OrderLifecycleService(CommerceTransactionRunner transactions, TimeProvider clock)
{
    public static bool CanTransition(OrderStatus current, OrderStatus next) => Enum.IsDefined(next) && (current == next || current switch
    {
        OrderStatus.Pending => next is OrderStatus.Processing or OrderStatus.Canceled,
        OrderStatus.Processing => next is OrderStatus.Shipped or OrderStatus.Canceled,
        OrderStatus.Shipped => next is OrderStatus.Delivered or OrderStatus.FailedDelivery,
        _ => false
    });

    public static bool CanRequestTransition(Order order, OrderStatus next) =>
        CanTransition(order.Status, next) &&
        (!(next is OrderStatus.Canceled or OrderStatus.FailedDelivery) || !order.PaidAtUtc.HasValue);

    internal static async Task<Order> LockOrderAsync(AppDbContext db, int id, CancellationToken ct) =>
        await db.Orders.FromSqlInterpolated($"SELECT * FROM [Orders] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {id}")
            .SingleOrDefaultAsync(ct) ?? throw new CommerceRuleException("الطلب غير موجود.");

    public Task<int> TransitionAsync(int id, OrderStatus next, byte[] rowVersion, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            var order = await LockOrderAsync(db, id, ct);
            if (!CanTransition(order.Status, next)) throw new CommerceRuleException("انتقال حالة الطلب غير مسموح.");
            if (order.Status == next) return id;
            CheckVersion(order, rowVersion);
            if (!CanRequestTransition(order, next))
                throw new CommerceRuleException("تم تحصيل الطلب؛ يجب معالجة المبلغ قبل إغلاقه كطلب غير مكتمل.");
            var before = order.Status;
            order.Status = next;
            if (next == OrderStatus.Delivered) order.DeliveredAtUtc = clock.GetUtcNow().UtcDateTime;
            var redemption = await db.OrderPromotions.SingleOrDefaultAsync(x => x.OrderId == id, ct);
            if (next is OrderStatus.Canceled or OrderStatus.FailedDelivery && redemption?.State == RedemptionState.Reserved)
                Release(redemption, next.ToString(), clock.GetUtcNow().UtcDateTime);
            CompleteIfCollected(order, redemption);
            BusinessAudit.Add(db, clock, actor, "Order.Status", "Order", id, $"{before} -> {next}");
            new NotificationService(db).AddOrderStatusNotification(order);
            return id;
        }, ct);

    // Launch uses cash on delivery. Collection is confirmed after delivery, never inferred from it.
    public Task<int> ConfirmCollectionAsync(int id, byte[] rowVersion, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            var order = await LockOrderAsync(db, id, ct);
            if (order.PaidAtUtc.HasValue) return id;
            CheckVersion(order, rowVersion);
            if (order.Status != OrderStatus.Delivered || !order.DeliveredAtUtc.HasValue)
                throw new CommerceRuleException("أكد التسليم الفعلي قبل تسجيل تحصيل الدفع عند الاستلام.");
            order.CollectedAmount = order.Total;
            order.PaidAtUtc = clock.GetUtcNow().UtcDateTime;
            var redemption = await db.OrderPromotions.SingleOrDefaultAsync(x => x.OrderId == id, ct);
            CompleteIfCollected(order, redemption);
            BusinessAudit.Add(db, clock, actor, "Order.CollectionConfirmed", "Order", id, order.Total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            return id;
        }, ct);

    private void CompleteIfCollected(Order order, OrderPromotion? redemption)
    {
        if (order.Status != OrderStatus.Delivered || !order.DeliveredAtUtc.HasValue || !order.PaidAtUtc.HasValue || order.CompletedAtUtc.HasValue) return;
        order.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        if (redemption?.State == RedemptionState.Reserved)
        {
            redemption.State = RedemptionState.Consumed;
            redemption.ConsumedAtUtc = order.CompletedAtUtc;
        }
    }

    internal static void Release(OrderPromotion redemption, string reason, DateTime at)
    {
        if (redemption.State == RedemptionState.Released) return;
        redemption.State = RedemptionState.Released;
        redemption.ReleasedAtUtc = at;
        redemption.ReleaseReason = reason;
    }

    internal static void CheckVersion(Order order, byte[] version)
    {
        if (version.Length == 0 || !order.RowVersion.SequenceEqual(version))
            throw new CommerceRuleException("تم تحديث الطلب بواسطة مسؤول آخر. أعد تحميل الصفحة.");
    }
}
