using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed record RefundLineRequest(int OrderItemId, decimal Amount);
public sealed record RefundRequest(int OrderId, string IdempotencyKey, string Reason, decimal DeliveryAmount, IReadOnlyList<RefundLineRequest> Items);

public sealed class RefundService(CommerceTransactionRunner transactions, TimeProvider clock)
{
    public Task<int> RequestAsync(RefundRequest input, string actor, CancellationToken ct = default)
    {
        if (!Guid.TryParseExact(input.IdempotencyKey, "N", out _) || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500 ||
            input.DeliveryAmount < 0 || !Money.HasSupportedPrecision(input.DeliveryAmount) || input.Items.Count > 1000 ||
            input.Items.Any(x => x.Amount <= 0 || !Money.HasSupportedPrecision(x.Amount)) ||
            input.Items.Select(x => x.OrderItemId).Distinct().Count() != input.Items.Count ||
            input.Items.Sum(x => x.Amount) + input.DeliveryAmount <= 0)
            throw new CommerceRuleException("راجع سبب الاسترداد والمبالغ. يجب تحديد مبلغ موجب بمنزلتين عشريتين.");

        return transactions.ExecuteAsync(async db =>
        {
            var order = await OrderLifecycleService.LockOrderAsync(db, input.OrderId, ct);
            var existing = await db.Refunds.Include(x => x.Items).SingleOrDefaultAsync(x => x.OrderId == input.OrderId && x.IdempotencyKey == input.IdempotencyKey, ct);
            if (existing != null)
            {
                if (existing.DeliveryAmount != input.DeliveryAmount || existing.Reason != input.Reason.Trim() ||
                    !existing.Items.OrderBy(x => x.OrderItemId).Select(x => new RefundLineRequest(x.OrderItemId, x.Amount))
                        .SequenceEqual(input.Items.OrderBy(x => x.OrderItemId)))
                    throw new CommerceRuleException("تم استخدام رمز العملية لطلب استرداد مختلف. أعد تحميل الصفحة.");
                return existing.Id;
            }
            if (!order.CompletedAtUtc.HasValue || order.CollectedAmount != order.Total)
                throw new CommerceRuleException("يجب تأكيد اكتمال الطلب وتحصيل المبلغ قبل طلب الاسترداد.");
            var lines = await db.OrderItems.Where(x => x.OrderId == order.Id).ToDictionaryAsync(x => x.Id, ct);
            var prior = await db.RefundItems.Where(x => x.Refund.OrderId == order.Id && x.Refund.State != RefundState.Voided)
                .GroupBy(x => x.OrderItemId).Select(g => new { Id = g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Id, x => x.Amount, ct);
            foreach (var item in input.Items)
                if (!lines.TryGetValue(item.OrderItemId, out var original) ||
                    item.Amount > original.NetLineTotal - prior.GetValueOrDefault(item.OrderItemId))
                    throw new CommerceRuleException("المبلغ يتجاوز الرصيد المتبقي لأحد بنود الطلب.");
            var heldDelivery = await db.Refunds.Where(x => x.OrderId == order.Id && x.State != RefundState.Voided).SumAsync(x => x.DeliveryAmount, ct);
            if (input.DeliveryAmount > order.DeliveryFee - heldDelivery)
                throw new CommerceRuleException("مبلغ استرداد التوصيل يتجاوز رسم التوصيل الأصلي المتبقي.");
            var refund = new Refund
            {
                OrderId = order.Id, State = RefundState.Pending, IdempotencyKey = input.IdempotencyKey,
                Reason = input.Reason.Trim(), DeliveryAmount = input.DeliveryAmount, MerchandiseAmount = input.Items.Sum(x => x.Amount),
                RequestedBy = actor, RequestedAtUtc = clock.GetUtcNow().UtcDateTime,
                Items = input.Items.Select(x => new RefundItem { OrderItemId = x.OrderItemId, Amount = x.Amount }).ToList()
            };
            db.Refunds.Add(refund);
            await db.SaveChangesAsync(ct);
            BusinessAudit.Add(db, clock, actor, "Refund.Requested", "Refund", refund.Id, $"Order={order.Id}; {refund.Reason}");
            db.Entry(order).Property(x => x.Notes).IsModified = true;
            return refund.Id;
        }, ct);
    }

    public Task<int> DecideAsync(int orderId, int refundId, bool complete, string? reference, byte[] rowVersion, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            var order = await OrderLifecycleService.LockOrderAsync(db, orderId, ct);
            var refund = await db.Refunds.SingleOrDefaultAsync(x => x.Id == refundId && x.OrderId == orderId, ct)
                ?? throw new CommerceRuleException("طلب الاسترداد غير موجود.");
            var desired = complete ? RefundState.Completed : RefundState.Voided;
            reference = reference?.Trim();
            if (refund.State == desired)
            {
                if (complete && !string.Equals(reference, refund.DisbursementReference, StringComparison.Ordinal))
                    throw new CommerceRuleException("تم تأكيد الاسترداد بمرجع آخر.");
                return refundId;
            }
            if (refund.State != RefundState.Pending || rowVersion.Length == 0 || !refund.RowVersion.SequenceEqual(rowVersion))
                throw new CommerceRuleException("تم تحديث طلب الاسترداد. أعد تحميل الصفحة.");
            if (complete)
            {
                if (string.IsNullOrWhiteSpace(reference) || reference.Length > 100 ||
                    await db.Refunds.AnyAsync(x => x.DisbursementReference == reference, ct))
                    throw new CommerceRuleException("أدخل مرجع صرف فريدًا بعد رد المبلغ فعليًا.");
                refund.DisbursementReference = reference;
                refund.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
                refund.CompletedBy = actor;
                var completedMerchandise = await db.Refunds.Where(x => x.OrderId == orderId && x.State == RefundState.Completed).SumAsync(x => x.MerchandiseAmount, ct);
                if (completedMerchandise + refund.MerchandiseAmount == order.Subtotal - order.DiscountTotal)
                {
                    var redemption = await db.OrderPromotions.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
                    if (redemption?.Kind == PromotionKind.Student && redemption.State == RedemptionState.Consumed)
                        OrderLifecycleService.Release(redemption, "FullMerchandiseRefund", clock.GetUtcNow().UtcDateTime);
                }
            }
            refund.State = desired;
            db.Entry(order).Property(x => x.Notes).IsModified = true;
            BusinessAudit.Add(db, clock, actor, complete ? "Refund.DisbursementConfirmed" : "Refund.Voided", "Refund", refundId);
            return refundId;
        }, ct);
}
